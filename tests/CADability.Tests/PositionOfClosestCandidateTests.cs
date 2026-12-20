using CADability.GeoObject;
using System;
using System.Collections.Generic;

namespace CADability.Tests
{
    /// <summary>
    /// <see cref="ISurface.PositionOf"/> where the surface has more than one foot point close to the point: a narrow fold, a
    /// point near the axis of a tube. And on a periodic NURBS surface with creases close to its seam.
    /// </summary>
    [TestClass]
    public class PositionOfClosestCandidateTests
    {
        /// <summary>
        /// A fold: a strip that runs 8 in x, turns back in a narrow bend and returns <paramref name="gap"/> above itself.
        /// Cubic in u without multiple knots (smooth), linear in v between two rows 5 apart; the gap of the second row is
        /// half as wide again.
        /// </summary>
        internal static NurbsSurface Fold(double gap)
        {
            double[] x = { 0, 2, 4, 6, 8, 8, 6, 4, 2, 0 };
            GeoPoint[,] poles = new GeoPoint[x.Length, 2];
            for (int j = 0; j < 2; j++)
            {
                double g = j == 0 ? gap : 1.5 * gap;
                for (int i = 0; i < x.Length; i++) poles[i, j] = new GeoPoint(x[i], 5.0 * j, i < x.Length / 2 ? 0.0 : g);
            }
            double[] uKnots = { 0, 1, 2, 3, 4, 5, 6, 7 };
            int[] uMults = { 4, 1, 1, 1, 1, 1, 1, 4 };
            return new NurbsSurface(poles, null, uKnots, new double[] { 0.0, 1.0 }, uMults, new int[] { 2, 2 }, 3, 1, false, false);
        }

        /// <summary>
        /// A tube along y (from 0 to 5), whose section in the xz plane is the closed chain of the arcs given by
        /// <paramref name="arcs"/>: centre (x, z), radius, start angle and sweep angle (less than pi) of each, every arc
        /// starting where the one before ends. Rational quadratic in u with a double knot between the arcs: a crease where
        /// the arcs meet at an angle. The section of the second row is scaled by <paramref name="scale"/>.
        /// </summary>
        internal static NurbsSurface ArcTube(double[][] arcs, double scale, bool periodic)
        {
            int n = arcs.Length;
            GeoPoint[,] poles = new GeoPoint[2 * n + 1, 2];
            double[,] weights = new double[2 * n + 1, 2];
            for (int j = 0; j < 2; j++)
            {
                double f = j == 0 ? 1.0 : scale;
                for (int i = 0; i < n; i++)
                {
                    double cx = arcs[i][0], cz = arcs[i][1], r = arcs[i][2], a0 = arcs[i][3], sw = arcs[i][4];
                    double am = a0 + sw / 2.0, a1 = a0 + sw;
                    double rm = r / Math.Cos(sw / 2.0); // the intersection of the tangents at both ends
                    poles[2 * i, j] = new GeoPoint(f * (cx + r * Math.Cos(a0)), 5.0 * j, f * (cz + r * Math.Sin(a0)));
                    poles[2 * i + 1, j] = new GeoPoint(f * (cx + rm * Math.Cos(am)), 5.0 * j, f * (cz + rm * Math.Sin(am)));
                    poles[2 * i + 2, j] = new GeoPoint(f * (cx + r * Math.Cos(a1)), 5.0 * j, f * (cz + r * Math.Sin(a1)));
                    weights[2 * i, j] = 1.0;
                    weights[2 * i + 1, j] = Math.Cos(sw / 2.0);
                    weights[2 * i + 2, j] = 1.0;
                }
                poles[2 * n, j] = poles[0, j]; // closed exactly
            }
            double[] uKnots = new double[n + 1];
            int[] uMults = new int[n + 1];
            for (int i = 0; i <= n; i++)
            {
                uKnots[i] = i;
                uMults[i] = (i == 0 || i == n) ? 3 : 2;
            }
            return new NurbsSurface(poles, weights, uKnots, new double[] { 0.0, 1.0 }, uMults, new int[] { 2, 2 }, 2, 1, periodic, false);
        }

        /// <summary>
        /// A round tube of radius 1 along y: four quarter circles.
        /// </summary>
        internal static NurbsSurface RoundTube(bool periodic, double scale = 1.0)
        {
            double q = Math.PI / 2.0;
            return ArcTube(new double[][] { new double[] { 0, 0, 1, 0, q }, new double[] { 0, 0, 1, q, q }, new double[] { 0, 0, 1, 2 * q, q }, new double[] { 0, 0, 1, 3 * q, q } }, scale, periodic);
        }

        /// <summary>
        /// A tube with the section of a lens: two arcs of radius 2 and 120 degrees, which meet in two corners at
        /// x = +-sqrt(3). Each arc is made of two halves. The seam is at a corner, when <paramref name="seamAtCorner"/> is
        /// true, otherwise in the middle of the lower arc, where the surface is smooth.
        /// </summary>
        internal static NurbsSurface LensTube(bool seamAtCorner, bool periodic = true)
        {
            double t = Math.PI / 3.0; // half of an arc
            double[] lower1 = { 0, 1, 2, -Math.PI / 2 - t, t }, lower2 = { 0, 1, 2, -Math.PI / 2, t };
            double[] upper1 = { 0, -1, 2, Math.PI / 2 - t, t }, upper2 = { 0, -1, 2, Math.PI / 2, t };
            if (seamAtCorner) return ArcTube(new double[][] { lower1, lower2, upper1, upper2 }, 0.8, periodic);
            return ArcTube(new double[][] { lower2, upper1, upper2, lower1 }, 0.8, periodic);
        }

        /// <summary>
        /// A prism: the tube through a polygon in the xz plane (degree 1 in u), closed and periodic in u. The seam is at the
        /// first point.
        /// </summary>
        internal static NurbsSurface Prism(double[] xz, bool periodic = true)
        {
            int n = xz.Length / 2;
            GeoPoint[,] poles = new GeoPoint[n + 1, 2];
            for (int j = 0; j < 2; j++)
            {
                double f = j == 0 ? 1.0 : 0.8;
                for (int i = 0; i <= n; i++) poles[i, j] = new GeoPoint(f * xz[2 * (i % n)], 5.0 * j, f * xz[2 * (i % n) + 1]);
            }
            double[] uKnots = new double[n + 1];
            int[] uMults = new int[n + 1];
            for (int i = 0; i <= n; i++)
            {
                uKnots[i] = i;
                uMults[i] = (i == 0 || i == n) ? 2 : 1;
            }
            return new NurbsSurface(poles, null, uKnots, new double[] { 0.0, 1.0 }, uMults, new int[] { 2, 2 }, 1, 1, periodic, false);
        }

        internal static NurbsSurface Fixture(string name)
        {
            switch (name)
            {
                case "fold 0.2": return Fold(0.2);
                case "fold 0.05": return Fold(0.05);
                case "tube": return RoundTube(false);
                case "tube periodic": return RoundTube(true);
                case "cone periodic": return RoundTube(true, 0.5);
                case "lens, seam at a corner": return LensTube(true);
                case "lens, seam on an arc": return LensTube(false);
                // a square with the seam at a corner
                case "square, seam at a corner": return Prism(new double[] { 1, 1, -1, 1, -1, -1, 1, -1 });
                // a square with the seam in the middle of a side
                case "square, seam on a side": return Prism(new double[] { 1, 0, 1, 1, -1, 1, -1, -1, 1, -1 });
                // a star with the seam at an inner (concave) corner
                case "star, seam at an inner corner": return Prism(new double[] { 0.8, 0, 1.5, 1.5, 0, 0.8, -1.5, 1.5, -0.8, 0, -1.5, -1.5, 0, -0.8, 1.5, -1.5 });
                default: throw new ArgumentException(name);
            }
        }

        /// <summary>
        /// Points of the surface on a grid, to find a point of the surface close to a given point: the closest point of the
        /// surface is not further away than the closest one of these.
        /// </summary>
        internal static GeoPoint[] Samples(NurbsSurface surface, int nu, int nv)
        {
            surface.GetNaturalBounds(out double umin, out double umax, out double vmin, out double vmax);
            GeoPoint[] res = new GeoPoint[(nu + 1) * (nv + 1)];
            for (int i = 0; i <= nu; i++)
            {
                for (int j = 0; j <= nv; j++)
                {
                    // not exactly the end: a periodic surface would take the start for it, which is the same point anyhow
                    double u = umin + (umax - umin) * Math.Min(i, nu - 1e-9) / nu;
                    res[i * (nv + 1) + j] = surface.PointAt(new GeoPoint2D(u, vmin + (vmax - vmin) * j / nv));
                }
            }
            return res;
        }
        internal static double Closest(GeoPoint[] samples, GeoPoint p)
        {
            double res = double.MaxValue;
            for (int i = 0; i < samples.Length; i++)
            {
                double dx = samples[i].x - p.x, dy = samples[i].y - p.y, dz = samples[i].z - p.z;
                double d = dx * dx + dy * dy + dz * dz;
                if (d < res) res = d;
            }
            return Math.Sqrt(res);
        }

        /// <summary>
        /// Test points: <paramref name="count"/> positions of the surface, a part of them within 2 % of the period next to the
        /// seam when <paramref name="atSeam"/> is true, each with the point <paramref name="maxOffset"/> times a random
        /// number between -1 and 1 off the surface along the normal there. v stays 5 % away from the open ends.
        /// </summary>
        internal static IEnumerable<(GeoPoint2D uv, double offset, GeoPoint p)> Points(NurbsSurface surface, int count, double maxOffset, bool atSeam, int seed)
        {
            Random rnd = new Random(seed);
            surface.GetNaturalBounds(out double umin, out double umax, out double vmin, out double vmax);
            for (int i = 0; i < count; i++)
            {
                double u = umin + (umax - umin) * rnd.NextDouble();
                double v = vmin + (vmax - vmin) * (0.05 + 0.9 * rnd.NextDouble());
                double s = rnd.NextDouble();
                if (atSeam && i % 3 != 0) u = (i % 3 == 1) ? umin + (umax - umin) * 0.02 * s : umax - (umax - umin) * 0.02 * s;
                u = Math.Max(umin + 1e-9, Math.Min(umax - 1e-9, u));
                GeoPoint2D uv = new GeoPoint2D(u, v);
                GeoVector normal = surface.GetNormal(uv);
                normal.Norm();
                double offset = maxOffset * (2.0 * rnd.NextDouble() - 1.0);
                yield return (uv, offset, surface.PointAt(uv) + offset * normal);
            }
        }

        /// <summary>
        /// For a point off the surface PositionOf returns the closest point of the surface, also where the surface has several
        /// foot points close to the point or a strong curvature. Before, on the folds the foot point on the own side was
        /// answered for a point that is closer to the other side (up to 0.1 too far with a gap of 0.2), and a point further
        /// off than 0.9 times the radius of curvature (in the bend of a fold, near the axis of a tube or almost a radius
        /// outside of it) got a position up to 0.66 too far away. The fixtures with creases were right before; they show that
        /// the search goes on across the seam of a periodic surface.
        /// </summary>
        [TestMethod]
        [DataRow("fold 0.2", 0.15, false)]
        [DataRow("fold 0.05", 0.04, false)]
        [DataRow("tube", 0.98, false)]
        [DataRow("tube periodic", 0.98, false)]
        [DataRow("cone periodic", 0.6, false)]
        [DataRow("lens, seam at a corner", 0.95, true)]
        [DataRow("lens, seam on an arc", 0.95, true)]
        [DataRow("square, seam at a corner", 0.95, true)]
        [DataRow("square, seam on a side", 0.3, true)]
        [DataRow("star, seam at an inner corner", 0.75, true)]
        public void PositionOf_finds_the_closest_point_for_a_point_off_the_surface(string fixture, double maxOffset, bool atSeam)
        {
            NurbsSurface surface = Fixture(fixture);
            GeoPoint[] samples = Samples(surface, 2000, 40);
            int count = 0;
            double max = 0.0;
            string worst = "";
            foreach ((GeoPoint2D uv, double offset, GeoPoint p) in Points(surface, 1000, maxOffset, atSeam, 3))
            {
                GeoPoint2D found = surface.PositionOf(p);
                double distance = surface.PointAt(found) | p;
                // the closest point of the surface is at least as close as the closest of the samples
                double error = distance - Closest(samples, p);
                if (error > 1e-9) ++count;
                if (error > max)
                {
                    max = error;
                    worst = $"the point {offset:g3} off the surface at {uv} is found at {found}, {distance:g6} away; a point of the surface is {Closest(samples, p):g6} away";
                }
            }
            Assert.AreEqual(0, count, $"points with a closer point of the surface than the one found; {worst}");
        }

        /// <summary>
        /// A point of the surface is found where it is, also on a fold, where the other side is close, and next to the seam.
        /// (This was right before.)
        /// </summary>
        [TestMethod]
        [DataRow("fold 0.2", false)]
        [DataRow("fold 0.05", false)]
        [DataRow("tube periodic", true)]
        [DataRow("lens, seam at a corner", true)]
        [DataRow("lens, seam on an arc", true)]
        [DataRow("square, seam on a side", true)]
        [DataRow("star, seam at an inner corner", true)]
        public void PositionOf_finds_a_point_of_the_surface(string fixture, bool atSeam)
        {
            NurbsSurface surface = Fixture(fixture);
            foreach ((GeoPoint2D uv, double offset, GeoPoint p) in Points(surface, 1000, 0.0, atSeam, 5))
            {
                GeoPoint2D found = surface.PositionOf(p);
                Assert.IsTrue((surface.PointAt(found) | p) < 1e-8, $"the point at {uv} is found at {found}, which is {surface.PointAt(found) | p:g3} away");
            }
        }

        /// <summary>
        /// Points inside and outside of a round tube of radius 1, at the distance <paramref name="radius"/> from its axis: the
        /// closest point of the tube is |1 - radius| away, on the same side of the axis. Before, a point closer to the axis
        /// than 0.1 or further away than 1.9 was not found: the result was a position up to 0.5 further away.
        /// </summary>
        [TestMethod]
        [DataRow(false, 0.02)]
        [DataRow(false, 0.08)]
        [DataRow(true, 0.02)]
        [DataRow(true, 0.08)]
        [DataRow(true, 0.5)]
        [DataRow(false, 1.5)]
        [DataRow(false, 1.95)]
        [DataRow(true, 1.95)]
        [DataRow(true, 2.5)]
        public void PositionOf_finds_the_near_side_of_a_tube(bool periodic, double radius)
        {
            NurbsSurface surface = RoundTube(periodic);
            for (int i = 0; i < 360; i += 7)
            {
                double a = i * Math.PI / 180.0;
                GeoPoint p = new GeoPoint(radius * Math.Cos(a), 0.3 + 4.4 * i / 360.0, radius * Math.Sin(a));
                GeoPoint2D found = surface.PositionOf(p);
                GeoPoint foot = surface.PointAt(found);
                Assert.AreEqual(Math.Abs(1.0 - radius), foot | p, 1e-8, $"the point at {i} degrees, {radius} from the axis, is found at {found}");
                Assert.IsTrue(foot.x * p.x + foot.z * p.z > 0.0, $"the point at {i} degrees, {radius} from the axis, is found on the far side at {found}");
            }
        }

        /// <summary>
        /// A point beyond the open end of a surface gets a position outside of the bounds, next to the place where it left
        /// the surface (the surface is continued with the tangent plane at the border), as before.
        /// </summary>
        [TestMethod]
        [DataRow("fold 0.2")]
        [DataRow("tube periodic")]
        public void a_point_beyond_the_border_is_outside_of_the_bounds(string fixture)
        {
            NurbsSurface surface = Fixture(fixture);
            surface.GetNaturalBounds(out double umin, out double umax, out double vmin, out double vmax);
            Random rnd = new Random(5);
            for (int i = 0; i < 100; i++)
            {
                // on the fold only on the lower side, away from the bend
                GeoPoint2D uv = new GeoPoint2D(umin + (umax - umin) * (0.05 + 0.25 * rnd.NextDouble()), vmin);
                surface.DerivativeAt(uv, out GeoPoint location, out GeoVector du, out GeoVector dv);
                GeoPoint2D found = surface.PositionOf(location - 0.01 * dv);
                Assert.IsTrue(found.y < -0.009 && found.y > -0.011 && Math.Abs(found.x - uv.x) < 0.01, $"0.01 beyond the border at {uv}: found at {found}");
            }
        }
    }
}
