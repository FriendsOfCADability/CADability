using CADability.GeoObject;
using System;
using System.Collections.Generic;

namespace CADability.Tests
{
    /// <summary>
    /// <see cref="ISurface.PositionOf"/> on NURBS surfaces with creases: pieces which meet at an angle in knots of the
    /// multiplicity of the degree, e.g. the surface a ruled surface between two polylines is written with to a STEP file.
    /// </summary>
    [TestClass]
    public class NurbsSurfaceCreaseTests
    {
        /// <summary>
        /// A strip with creases along v: its u direction is made of <paramref name="pieces"/> Bezier pieces of degree
        /// <paramref name="degree"/>, joined with knots of the multiplicity of the degree (C0), its v direction is linear between
        /// two rows 5 apart. The pieces go up and down by <paramref name="height"/>; for a degree above 1 they bulge when
        /// <paramref name="bulge"/> is not 0, otherwise their poles are on a line. The second row has a different height, so the
        /// surface is twisted.
        /// </summary>
        internal static NurbsSurface Strip(int degree, int pieces, double height, double bulge, double length = 10.0)
        {
            int nu = pieces * degree + 1;
            GeoPoint[,] poles = new GeoPoint[nu, 2];
            for (int j = 0; j < 2; j++)
            {
                double h = j == 0 ? height : 0.6 * height;
                for (int i = 0; i < pieces; i++)
                {
                    GeoPoint a = new GeoPoint(length * i / pieces, 5.0 * j, (i % 2 == 0) ? 0.0 : h);
                    GeoPoint b = new GeoPoint(length * (i + 1) / pieces, 5.0 * j, (i % 2 == 0) ? h : 0.0);
                    for (int k = 0; k <= degree; k++)
                    {
                        double t = (double)k / degree;
                        GeoPoint p = a + t * (b - a);
                        // the bulge is perpendicular to the chord, in the xz plane
                        GeoVector perp = new GeoVector(-(b.z - a.z), 0.0, b.x - a.x);
                        perp.Norm();
                        poles[i * degree + k, j] = p + (4.0 * t * (1.0 - t) * bulge) * perp;
                    }
                }
            }
            double[] uKnots = new double[pieces + 1];
            int[] uMults = new int[pieces + 1];
            for (int i = 0; i <= pieces; i++)
            {
                uKnots[i] = (double)i / pieces;
                uMults[i] = (i == 0 || i == pieces) ? degree + 1 : degree;
            }
            return new NurbsSurface(poles, null, uKnots, new double[] { 0.0, 1.0 }, uMults, new int[] { 2, 2 }, degree, 1, false, false);
        }

        /// <summary>
        /// The point of the surface closest to <paramref name="p"/>, searched piece by piece from a grid of start positions
        /// with a Gauss-Newton iteration that is kept inside the piece.
        /// </summary>
        internal static GeoPoint2D ClosestPoint(NurbsSurface surface, GeoPoint p, out double distance)
        {
            double[] uKnots = surface.UKnots;
            double[] vKnots = surface.VKnots;
            GeoPoint2D best = GeoPoint2D.Origin;
            distance = double.MaxValue;
            for (int i = 0; i < uKnots.Length - 1; i++)
            {
                for (int j = 0; j < vKnots.Length - 1; j++)
                {
                    double u0 = uKnots[i], u1 = uKnots[i + 1], v0 = vKnots[j], v1 = vKnots[j + 1];
                    // a small step inside, so the derivatives are those of this piece
                    double eu = (u1 - u0) * 1e-9, ev = (v1 - v0) * 1e-9;
                    GeoPoint2D start = GeoPoint2D.Origin;
                    double dstart = double.MaxValue;
                    const int n = 8;
                    for (int k = 0; k <= n; k++)
                    {
                        for (int l = 0; l <= n; l++)
                        {
                            GeoPoint2D uv = new GeoPoint2D(u0 + eu + (u1 - u0 - 2 * eu) * k / n, v0 + ev + (v1 - v0 - 2 * ev) * l / n);
                            double d = surface.PointAt(uv) | p;
                            if (d < dstart) { dstart = d; start = uv; }
                        }
                    }
                    GeoPoint2D pos = start;
                    for (int it = 0; it < 50; it++)
                    {
                        surface.DerivativeAt(pos, out GeoPoint loc, out GeoVector du, out GeoVector dv);
                        GeoVector r = p - loc;
                        double a = du * du, b = du * dv, c = dv * dv, e = du * r, f = dv * r;
                        double det = a * c - b * b;
                        if (Math.Abs(det) < 1e-30) break;
                        double su = (e * c - f * b) / det, sv = (a * f - b * e) / det;
                        GeoPoint2D next = new GeoPoint2D(Math.Min(u1 - eu, Math.Max(u0 + eu, pos.x + su)), Math.Min(v1 - ev, Math.Max(v0 + ev, pos.y + sv)));
                        if ((next | pos) < 1e-14) { pos = next; break; }
                        // on the border of the piece: slide along it
                        if ((next.x == u0 + eu || next.x == u1 - eu) && (next.y != v0 + ev && next.y != v1 - ev) && c > 0)
                        {
                            GeoVector r1 = p - surface.PointAt(new GeoPoint2D(next.x, pos.y));
                            next.y = Math.Min(v1 - ev, Math.Max(v0 + ev, pos.y + (surface.VDirection(new GeoPoint2D(next.x, pos.y)) * r1) / c));
                        }
                        else if ((next.y == v0 + ev || next.y == v1 - ev) && (next.x != u0 + eu && next.x != u1 - eu) && a > 0)
                        {
                            GeoVector r1 = p - surface.PointAt(new GeoPoint2D(pos.x, next.y));
                            next.x = Math.Min(u1 - eu, Math.Max(u0 + eu, pos.x + (surface.UDirection(new GeoPoint2D(pos.x, next.y)) * r1) / a));
                        }
                        pos = next;
                    }
                    double dd = surface.PointAt(pos) | p;
                    if (dd > dstart) { dd = dstart; pos = start; }
                    if (dd < distance) { distance = dd; best = pos; }
                }
            }
            return best;
        }

        /// <summary>
        /// A strip of <paramref name="pieces"/> quarter circles as rational quadratic pieces, which meet in corners, between two
        /// rows of different radius.
        /// </summary>
        internal static NurbsSurface ArcStrip(int pieces)
        {
            int nu = pieces * 2 + 1;
            GeoPoint[,] poles = new GeoPoint[nu, 2];
            double[,] weights = new double[nu, 2];
            for (int j = 0; j < 2; j++)
            {
                double rad = j == 0 ? 1.0 : 0.7;
                for (int i = 0; i < pieces; i++)
                {
                    // a quarter circle from (x0, 0) over the top to (x0 + 2 r, 0) would be a half circle; here: up and to the right
                    double x0 = 2.0 * i;
                    poles[2 * i, j] = new GeoPoint(x0, 5.0 * j, 0.0);
                    poles[2 * i + 1, j] = new GeoPoint(x0, 5.0 * j, rad);
                    poles[2 * i + 2, j] = new GeoPoint(x0 + 2.0, 5.0 * j, 0.0);
                    weights[2 * i, j] = 1.0;
                    weights[2 * i + 1, j] = Math.Sqrt(0.5);
                    weights[2 * i + 2, j] = 1.0;
                }
            }
            double[] uKnots = new double[pieces + 1];
            int[] uMults = new int[pieces + 1];
            for (int i = 0; i <= pieces; i++)
            {
                uKnots[i] = i;
                uMults[i] = (i == 0 || i == pieces) ? 3 : 2;
            }
            return new NurbsSurface(poles, weights, uKnots, new double[] { 0.0, 1.0 }, uMults, new int[] { 2, 2 }, 2, 1, false, false);
        }

        /// <summary>
        /// The same surface with u and v exchanged: the creases are along u.
        /// </summary>
        internal static NurbsSurface Exchanged(NurbsSurface surface)
        {
            GeoPoint[,] poles = surface.Poles;
            double[,] weights = surface.Weights;
            GeoPoint[,] p = new GeoPoint[poles.GetLength(1), poles.GetLength(0)];
            double[,] w = weights == null ? null : new double[poles.GetLength(1), poles.GetLength(0)];
            for (int i = 0; i < poles.GetLength(0); i++)
            {
                for (int j = 0; j < poles.GetLength(1); j++)
                {
                    p[j, i] = poles[i, j];
                    if (w != null) w[j, i] = weights[i, j];
                }
            }
            return new NurbsSurface(p, w, surface.VKnots, surface.UKnots, surface.VDegree, surface.UDegree, false, false);
        }

        private static NurbsSurface Fixture(string name)
        {
            switch (name)
            {
                case "zigzag6": return Strip(1, 6, 2.0, 0.0);
                case "zigzag50": return Strip(1, 50, 0.5, 0.0);
                case "cubicLines6": return Strip(3, 6, 2.0, 0.0);
                case "cubicBulged6": return Strip(3, 6, 2.0, 0.4);
                case "cubicBulged50": return Strip(3, 50, 0.5, 0.05);
                case "quadraticBulged6": return Strip(2, 6, 2.0, 0.4);
                case "arcs5": return ArcStrip(5);
                case "zigzag6 along u": return Exchanged(Strip(1, 6, 2.0, 0.0));
                case "cubicBulged6 along u": return Exchanged(Strip(3, 6, 2.0, 0.4));
                case "arcs5 along u": return Exchanged(ArcStrip(5));
                default: throw new ArgumentException(name);
            }
        }

        /// <summary>
        /// Positions for the tests: anywhere, close to a crease on either side and exactly on a crease.
        /// </summary>
        private static IEnumerable<GeoPoint2D> Positions(NurbsSurface surface, int count)
        {
            Random rnd = new Random(7);
            surface.GetNaturalBounds(out double umin, out double umax, out double vmin, out double vmax);
            // the creases of the fixtures are all inner knots of the direction with more than one piece
            double[] uKnots = surface.UKnots, vKnots = surface.VKnots;
            List<double> us = new List<double>(), vs = new List<double>();
            foreach (double u in uKnots) if (u > umin && u < umax && !us.Contains(u)) us.Add(u);
            foreach (double v in vKnots) if (v > vmin && v < vmax && !vs.Contains(v)) vs.Add(v);
            for (int i = 0; i < count; i++)
            {
                GeoPoint2D uv = new GeoPoint2D(umin + (umax - umin) * rnd.NextDouble(), vmin + (vmax - vmin) * rnd.NextDouble());
                double offset = i % 3 == 1 ? (rnd.NextDouble() - 0.5) * 0.02 : 0.0; // of the distance of the knots
                if (i % 3 != 0)
                {
                    if (us.Count > 0) uv.x = us[rnd.Next(us.Count)] + offset * (umax - umin) / (us.Count + 1);
                    if (vs.Count > 0) uv.y = vs[rnd.Next(vs.Count)] + offset * (vmax - vmin) / (vs.Count + 1);
                }
                yield return uv;
            }
        }

        /// <summary>
        /// A point of a surface with creases is found by PositionOf, also when it is close to a crease or on it. Before, the
        /// position was up to 0.04 off (the surfaces are 10 long), most often next to a crease.
        /// </summary>
        [TestMethod]
        [DataRow("zigzag6")]
        [DataRow("zigzag50")]
        [DataRow("cubicLines6")]
        [DataRow("cubicBulged6")]
        [DataRow("cubicBulged50")]
        [DataRow("quadraticBulged6")]
        [DataRow("arcs5")]
        [DataRow("zigzag6 along u")]
        [DataRow("cubicBulged6 along u")]
        [DataRow("arcs5 along u")]
        public void PositionOf_finds_a_point_of_the_surface(string fixture)
        {
            NurbsSurface surface = Fixture(fixture);
            double max = 0.0;
            string worst = "";
            foreach (GeoPoint2D uv in Positions(surface, 600))
            {
                GeoPoint p = surface.PointAt(uv);
                GeoPoint2D found = surface.PositionOf(p);
                double error = surface.PointAt(found) | p;
                if (error > max)
                {
                    max = error;
                    worst = $"the point at {uv} is found at {found}";
                }
            }
            Assert.IsTrue(max < 1e-8, $"{worst}, which is {max:g3} away");
        }

        /// <summary>
        /// For a point off a surface with creases PositionOf returns the closest point of the surface: the foot point, the
        /// crease when the point is beyond a convex crease (there is no foot point then), and the closer one of the two foot
        /// points in a concave crease. Before, the result was up to 2 further away than the closest point.
        /// </summary>
        [TestMethod]
        [DataRow("zigzag6")]
        [DataRow("zigzag50")]
        [DataRow("cubicLines6")]
        [DataRow("cubicBulged6")]
        [DataRow("cubicBulged50")]
        [DataRow("quadraticBulged6")]
        [DataRow("arcs5")]
        [DataRow("zigzag6 along u")]
        [DataRow("cubicBulged6 along u")]
        [DataRow("arcs5 along u")]
        public void PositionOf_finds_the_closest_point_for_a_point_off_the_surface(string fixture)
        {
            NurbsSurface surface = Fixture(fixture);
            surface.GetNaturalBounds(out double umin, out double umax, out double vmin, out double vmax);
            Random rnd = new Random(11);
            double max = 0.0;
            string worst = "";
            foreach (GeoPoint2D uv in Positions(surface, 300))
            {
                // the normal of one side of the crease
                GeoPoint2D inside = new GeoPoint2D(Math.Min(umax - 1e-9, Math.Max(umin + 1e-9, uv.x + 1e-9)), Math.Min(vmax - 1e-9, Math.Max(vmin + 1e-9, uv.y + 1e-9)));
                GeoVector normal = surface.GetNormal(inside);
                normal.Norm();
                double offset = (rnd.NextDouble() - 0.5) * 0.6;
                GeoPoint p = surface.PointAt(uv) + offset * normal;
                GeoPoint2D found = surface.PositionOf(p);
                ClosestPoint(surface, p, out double closest);
                double error = (surface.PointAt(found) | p) - closest;
                if (error > max)
                {
                    max = error;
                    worst = $"the point {offset:g3} off the surface at {uv} is found at {found}, {surface.PointAt(found) | p:g6} away; the closest point is {closest:g6} away";
                }
            }
            Assert.IsTrue(max < 1e-7, worst);
        }

        /// <summary>
        /// Only a knot where the surface really has a kink is a crease: pieces that join smoothly with knots of the
        /// multiplicity of the degree (a surface of Bezier pieces) are handled as before.
        /// </summary>
        [TestMethod]
        public void only_a_kink_is_a_crease()
        {
            Strip(3, 6, 0.0, 0.0).GetCreases(out double[] u, out double[] v); // all poles on two lines
            Assert.AreEqual(0, u.Length + v.Length, "a plane of six cubic pieces");
            Strip(3, 6, 2.0, 0.4).GetCreases(out u, out v);
            Assert.AreEqual(5, u.Length, "six cubic pieces with corners, in u");
            Assert.AreEqual(0, v.Length, "six cubic pieces with corners, in v");
            Exchanged(ArcStrip(5)).GetCreases(out u, out v);
            Assert.AreEqual(0, u.Length, "five arcs along v, in u");
            Assert.AreEqual(4, v.Length, "five arcs along v, in v");
        }

        /// <summary>
        /// A point beyond the border of a surface with creases gets a position outside of the bounds, next to the place where
        /// it left the surface, as on a surface without creases (the surface is continued with the tangent plane at the border).
        /// </summary>
        [TestMethod]
        [DataRow("zigzag6")]
        [DataRow("cubicBulged6")]
        public void a_point_beyond_the_border_is_outside_of_the_bounds(string fixture)
        {
            NurbsSurface surface = Fixture(fixture);
            Random rnd = new Random(5);
            for (int i = 0; i < 100; i++)
            {
                GeoPoint2D uv = new GeoPoint2D(0.02 + 0.96 * rnd.NextDouble(), 0.0);
                surface.DerivativeAt(uv, out GeoPoint location, out GeoVector du, out GeoVector dv);
                GeoPoint2D found = surface.PositionOf(location - 0.05 * dv);
                Assert.IsTrue(found.y < -0.04 && found.y > -0.06 && Math.Abs(found.x - uv.x) < 0.01, $"0.05 beyond the border at {uv}: found at {found}");
            }
        }
    }
}
