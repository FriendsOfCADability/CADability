using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// Regression for issue #576: a B-spline surface that is closed in one direction and has an unclamped (periodic) knot
    /// vector there is only defined on [t(p), t(m-p)] of its expanded knot vector, which is one period. The import trimmed it
    /// to the second and the second last distinct knot instead, which can be more than one period: the surface overlapped
    /// itself, the edges did not fit, and the faces were inconsistent.
    /// </summary>
    [TestClass]
    public class StepPeriodicBSplineSurfaceTests
    {
        [TestMethod]
        // degree 1: the second distinct knot is t(p), so the old and the new range agree
        [DataRow(1, new int[] { 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1 }, -0.125, 0.0, 1.0)]
        // degree 3 with all multiplicities 1: t(3) is the fourth knot
        [DataRow(3, new int[] { 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1 }, -0.375, 0.0, 1.0)]
        // degree 3, double knots at the ends of the period, as in the file of the issue: t(3) is the third distinct knot
        [DataRow(3, new int[] { 1, 1, 2, 1, 1, 1, 1, 1, 1, 1, 2, 1, 1 }, -0.25, 0.0, 1.0)]
        // clamped ends: the whole range
        [DataRow(3, new int[] { 4, 1, 1, 4 }, 0.0, 0.0, 1.0)]
        public void periodic_domain_is_from_t_p_to_t_m_minus_p(int degree, int[] mults, double firstKnot, double start, double end)
        {
            double h = 0.125;
            double[] knots = new double[mults.Length];
            for (int i = 0; i < knots.Length; i++) knots[i] = firstKnot + i * h;
            if (firstKnot == 0.0) knots = Enumerable.Range(0, mults.Length).Select(i => (double)i / (mults.Length - 1)).ToArray();
            (double s, double e) = ImportStep.PeriodicDomain(knots, mults, degree);
            Assert.AreEqual(start, s, 1e-12, "start");
            Assert.AreEqual(end, e, 1e-12, "end");
        }

        /// <summary>
        /// A ring of height 5 around the z-axis: degree 1 in u (two rows of poles at z = 0 and z = 5), degree 3 in v with a periodic,
        /// unclamped knot vector of period 1, knot distance 1/<paramref name="intervals"/>. <paramref name="doubleKnotAtSeam"/> gives the knots of the file in
        /// the issue: multiplicity 2 at 0 and 1, and two knots of multiplicity 1 outside the period on both sides.
        /// </summary>
        private static (GeoPoint[,] poles, double[] uKnots, double[] vKnots, int[] uMults, int[] vMults) Ring(bool doubleKnotAtSeam, int intervals, double lobes)
        {
            double h = 1.0 / intervals;
            const int p = 3;
            List<double> expanded = new List<double>(); // the expanded knot vector in v
            if (doubleKnotAtSeam)
            {   // -2h, -h, 0, 0, h, ... 7h, 1, 1, 1+h, 1+2h
                expanded.AddRange(new[] { -2 * h, -h });
                for (int k = 0; k <= intervals; k++)
                {
                    expanded.Add(k * h);
                    if (k == 0 || k == intervals) expanded.Add(k * h);
                }
                expanded.AddRange(new[] { 1 + h, 1 + 2 * h });
            }
            else
            {   // -3h .. 1+3h, uniform
                for (int k = -p; k <= intervals + p; k++) expanded.Add(k * h);
            }
            // the knots of one period repeat with the period 1: t(i+n) = t(i) + 1
            int n = expanded.Count(t => t >= 0 && t < 1 - 1e-12);
            int numPoles = expanded.Count - p - 1;
            // poles on a rounded triangle (a polygon profile like the taper of the issue) of mean radius 10, periodic with n;
            // the top row is smaller, so the surface is a polygon taper
            GeoPoint[,] poles = new GeoPoint[2, numPoles];
            for (int j = 0; j < numPoles; j++)
            {
                double a = 2 * Math.PI * (j % n) / n;
                double r = 10 + lobes * Math.Cos(3 * a);
                poles[0, j] = new GeoPoint(r * Math.Cos(a), r * Math.Sin(a), 0);
                poles[1, j] = new GeoPoint(0.8 * r * Math.Cos(a), 0.8 * r * Math.Sin(a), 5);
            }
            List<double> vKnots = new List<double>();
            List<int> vMults = new List<int>();
            foreach (double t in expanded)
            {
                if (vKnots.Count > 0 && Math.Abs(vKnots[vKnots.Count - 1] - t) < 1e-12) vMults[vMults.Count - 1]++;
                else
                {
                    vKnots.Add(t);
                    vMults.Add(1);
                }
            }
            return (poles, new double[] { 0, 1 }, vKnots.ToArray(), new int[] { 2, 2 }, vMults.ToArray());
        }

        [TestMethod]
        [DataRow(true, 8, 0.0)]
        [DataRow(false, 8, 0.0)]
        [DataRow(true, 64, 0.0)]
        [DataRow(false, 64, 0.0)]
        [DataRow(true, 8, 1.5)]
        [DataRow(false, 8, 1.5)]
        [DataRow(true, 64, 1.5)]
        [DataRow(false, 64, 1.5)]
        [DataRow(true, 72, 1.5)]
        [DataRow(true, 72, 3.0)]
        public void closed_surface_with_unclamped_knots_is_trimmed_to_one_period(bool doubleKnotAtSeam, int intervals, double lobes)
        {
            (GeoPoint[,] poles, double[] uKnots, double[] vKnots, int[] uMults, int[] vMults) = Ring(doubleKnotAtSeam, intervals, lobes);
            // the import normalises the knots to [0, 1], one period then has this length
            double period = 1.0 / (vKnots[vKnots.Length - 1] - vKnots[0]);
            double firstKnot = vKnots[0];

            ISurface surface = new ImportStep().MakeNurbsSurface(poles, null, uKnots, vKnots, uMults, vMults, 1, 3, false, true,
                ImportStep.BSplineSurfaceForm.Unspecified);

            Assert.IsInstanceOfType(surface, typeof(NurbsSurface));
            Assert.IsTrue(surface.IsVPeriodic, "periodic in v");
            Assert.AreEqual(period, surface.VPeriod, 1e-9, "the period must be one turn of the ring");
            surface.GetNaturalBounds(out double umin, out double umax, out double vmin, out double vmax);
            Assert.AreEqual(period, vmax - vmin, 1e-9, "the surface must not overlap itself");
            // the 2d curves of the edges in the file refer to the period [0, 1] of the original knots, so the seam must be there
            double v0 = (0.0 - firstKnot) * period, v1 = (1.0 - firstKnot) * period;
            Assert.AreEqual(v0, vmin, 1e-9, "start of the period");
            Assert.AreEqual(v1, vmax, 1e-9, "end of the period");
            for (int i = 0; i <= 4; i++)
            {
                double u = umin + i * (umax - umin) / 4;
                GeoPoint start = surface.PointAt(new GeoPoint2D(u, vmin));
                Assert.AreEqual(0.0, start | surface.PointAt(new GeoPoint2D(u, vmax)), 1e-9, "closed at the seam");
                // one turn: halfway round the ring the point is on the opposite side
                GeoPoint half = surface.PointAt(new GeoPoint2D(u, (vmin + vmax) / 2));
                Assert.IsTrue((start | half) > 10, "halfway round the ring");
            }
        }
    }
}
