using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// <see cref="NurbsSurface.GetCanonicalForm(double, BoundingRect?)"/> returns an analytic surface whose seam (u = 0) is on the
    /// opposite side of the NURBS surface (ported from ShapeIt 08e317b). Otherwise the seam could run through a face on this
    /// surface, its 2d curves would not be continuous, and the STEP import would split the face.
    /// The surfaces here are a quarter of a surface of revolution around the z-axis, from -45 to +45 degrees, so they cross the
    /// x-axis, where a seam would typically be. (A quarter torus is not tested: master's torus fit throws for it before the
    /// seam is moved.)
    /// </summary>
    [TestClass]
    public class NurbsCanonicalSeamTests
    {
        private static readonly double w = Math.Sqrt(0.5);

        /// <summary>
        /// The profile (x, z, weight) of degree <paramref name="vDegree"/> rotated around the z-axis from -45 to +45 degrees
        /// (one rational quadratic arc in u).
        /// </summary>
        private static NurbsSurface QuarterRevolution(double[] x, double[] z, double[] wv, int vDegree, double[] vKnots, int[] vMults)
        {
            // the quarter arc from -45 to 45 degrees: poles at -45, 0 (scaled by sqrt(2)), 45 degrees
            double[] cx = { w, 2 * w, w };
            double[] cy = { -w, 0, w };
            double[] wu = { 1, w, 1 };
            GeoPoint[,] poles = new GeoPoint[3, x.Length];
            double[,] weights = new double[3, x.Length];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < x.Length; j++)
                {
                    poles[i, j] = new GeoPoint(cx[i] * x[j], cy[i] * x[j], z[j]);
                    weights[i, j] = wu[i] * wv[j];
                }
            return new NurbsSurface(poles, weights, new double[] { 0, 1 }, vKnots, new int[] { 3, 3 }, vMults, 2, vDegree, false, false);
        }

        private static NurbsSurface QuarterSphere(double r)
            => QuarterRevolution(new[] { 0, r, r, r, 0 }, new[] { -r, -r, 0, r, r }, new[] { 1, w, 1, w, 1 }, 2, new double[] { 0, 1, 2 }, new[] { 3, 2, 3 });

        private static NurbsSurface QuarterCone(double x0, double z0, double x1, double z1)
            => QuarterRevolution(new[] { x0, x1 }, new[] { z0, z1 }, new[] { 1.0, 1.0 }, 1, new double[] { 0, 1 }, new[] { 2, 2 });

        /// <summary>
        /// All points of the NURBS surface must have u parameters on the canonical surface in one interval around pi, which does
        /// not contain the seam.
        /// </summary>
        private static void AssertSeamIsAway(NurbsSurface nurbs, Type expected)
        {
            ISurface canonical = nurbs.GetCanonicalForm(1e-6, null);
            Assert.IsNotNull(canonical, $"{expected.Name} not recognized");
            Assert.IsInstanceOfType(canonical, expected);
            Assert.IsTrue(canonical.IsUPeriodic);
            nurbs.GetNaturalBounds(out double umin, out double umax, out double vmin, out double vmax);
            for (int i = 0; i <= 10; i++)
                for (int j = 1; j < 10; j++)
                {   // v without the ends, which may be poles
                    GeoPoint2D uv = new GeoPoint2D(umin + i * (umax - umin) / 10, vmin + j * (vmax - vmin) / 10);
                    GeoPoint p = nurbs.PointAt(uv);
                    Assert.AreEqual(0.0, canonical.GetDistance(p), 1e-6, $"point of the NURBS surface at {uv}");
                    double u = canonical.PositionOf(p).x;
                    // the quarter covers pi/2, centered at pi: u in [3pi/4, 5pi/4]
                    Assert.AreEqual(Math.PI, u, Math.PI / 4 + 1e-6, $"u of the point at {uv} must be far from the seam");
                }
        }

        [TestMethod]
        public void the_seam_of_a_recognized_sphere_is_opposite_to_the_nurbs_surface()
        {
            AssertSeamIsAway(QuarterSphere(20), typeof(SphericalSurface));
        }

        [TestMethod]
        public void the_seam_of_a_recognized_cone_is_opposite_to_the_nurbs_surface()
        {
            AssertSeamIsAway(QuarterCone(10, 0, 4, 30), typeof(ConicalSurface));
        }
    }
}
