using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// Issue 409: <see cref="ICurve.IsClosed"/> of a <see cref="BSpline"/> answers whether the curve ends where it starts,
    /// as for every other curve, and <see cref="BSpline.IsPeriodic"/> whether its knot vector wraps around. Up to 1.x the
    /// public <c>BSpline.IsClosed</c> returned the periodic flag, so a clamped spline that ends where it starts counted as
    /// open. Splitting and trimming such a spline across its seam needs a way of its own, because the periodic one doubles
    /// the knot vector.
    /// </summary>
    [TestClass]
    public class BSplineIsClosedTests
    {
        /// <summary>A clamped cubic spline around a square of side 200, starting and ending at (100, 0, 0).</summary>
        private static BSpline ClosedCubic()
        {
            GeoPoint[] poles = {
                new GeoPoint(100, 0, 0), new GeoPoint(100, 100, 0), new GeoPoint(0, 100, 0), new GeoPoint(-100, 100, 0),
                new GeoPoint(-100, 0, 0), new GeoPoint(-100, -100, 0), new GeoPoint(0, -100, 0), new GeoPoint(100, -100, 0),
                new GeoPoint(100, 0, 0) };
            BSpline bsp = BSpline.Construct();
            Assert.IsTrue(bsp.SetData(3, poles, null, new double[] { 0, 1, 2, 3, 4, 5, 6 }, new[] { 4, 1, 1, 1, 1, 1, 4 }, false));
            return bsp;
        }

        /// <summary>The exact rational circle of radius 50 around the origin: degree 2, nine poles, clamped.</summary>
        private static BSpline NurbsCircle()
        {
            const double r = 50;
            GeoPoint[] poles = {
                new GeoPoint(r, 0, 0), new GeoPoint(r, r, 0), new GeoPoint(0, r, 0), new GeoPoint(-r, r, 0),
                new GeoPoint(-r, 0, 0), new GeoPoint(-r, -r, 0), new GeoPoint(0, -r, 0), new GeoPoint(r, -r, 0),
                new GeoPoint(r, 0, 0) };
            double w = Math.Sqrt(2.0) / 2.0;
            BSpline bsp = BSpline.Construct();
            Assert.IsTrue(bsp.SetData(2, poles, new[] { 1, w, 1, w, 1, w, 1, w, 1 }, new double[] { 0, 1, 2, 3, 4 }, new[] { 3, 2, 2, 2, 3 }, false));
            return bsp;
        }

        private static BSpline Closed(bool rational) => rational ? NurbsCircle() : ClosedCubic();

        private static BSpline OpenCubic()
        {
            BSpline bsp = BSpline.Construct();
            Assert.IsTrue(bsp.ThroughPoints(new[] { new GeoPoint(0, 0, 0), new GeoPoint(10, 5, 0), new GeoPoint(20, 0, 0), new GeoPoint(30, 4, 0) }, 3, false));
            return bsp;
        }

        /// <summary>Every point of <paramref name="part"/> lies on <paramref name="original"/>.</summary>
        private static void AssertOnCurve(ICurve original, ICurve part, string what)
        {
            for (int i = 0; i <= 100; i++)
            {
                GeoPoint p = part.PointAt(i / 100.0);
                Assert.IsTrue(original.DistanceTo(p) < 1e-6, $"{what}: point {i} {p} is not on the original curve");
            }
        }

        private static void AssertSamePoint(GeoPoint expected, GeoPoint actual, string what)
        {
            Assert.IsTrue((expected | actual) < 1e-8, $"{what}: expected {expected}, got {actual}");
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void AClampedSplineThatEndsWhereItStartsIsClosedButNotPeriodic(bool rational)
        {
            BSpline spline = Closed(rational);
            Assert.IsFalse(spline.IsPeriodic);
            Assert.IsTrue(((ICurve)spline).IsClosed);
        }

        [TestMethod]
        public void APeriodicSplineIsClosedAndPeriodic()
        {
            BSpline spline = BSpline.Construct();
            Assert.IsTrue(spline.ThroughPoints(new[] { new GeoPoint(0, 0, 0), new GeoPoint(10, 5, 0), new GeoPoint(20, 0, 0), new GeoPoint(10, -8, 0) }, 3, true));
            Assert.IsTrue(spline.IsPeriodic);
            Assert.IsTrue(((ICurve)spline).IsClosed);
        }

        [TestMethod]
        public void AnOpenSplineIsNotClosed()
        {
            BSpline spline = OpenCubic();
            Assert.IsFalse(spline.IsPeriodic);
            Assert.IsFalse(((ICurve)spline).IsClosed);
            Assert.AreEqual(0, ((ICurve)spline).Split(0.2, 0.6).Length, "an open spline has no seam to split across");
        }

        [TestMethod]
        public void ASplineWithoutDataIsNotEvaluated()
        {
            // a host application asks before it fills the spline with ThroughPoints
            BSpline spline = BSpline.Construct();
            Assert.IsFalse(((ICurve)spline).IsClosed);
            Assert.IsFalse(spline.IsPeriodic);
        }

        [TestMethod]
        [DataRow(false, 0.2, 0.6)]
        [DataRow(false, 0.7, 0.15)]
        [DataRow(true, 0.3, 0.8)]
        [DataRow(true, 0.0, 0.4)]
        [DataRow(true, 0.25, 1.0)]
        public void SplittingAClampedClosedSplineGivesTheInsideAndThePartAcrossTheSeam(bool rational, double position1, double position2)
        {
            BSpline spline = Closed(rational);
            ICurve curve = spline;
            double lower = Math.Min(position1, position2), upper = Math.Max(position1, position2);

            ICurve[] parts = curve.Split(position1, position2);

            Assert.AreEqual(2, parts.Length);
            AssertSamePoint(curve.PointAt(lower), parts[0].StartPoint, "start of the inside part");
            AssertSamePoint(curve.PointAt(upper), parts[0].EndPoint, "end of the inside part");
            AssertSamePoint(curve.PointAt(upper), parts[1].StartPoint, "start of the part across the seam");
            AssertSamePoint(curve.PointAt(lower), parts[1].EndPoint, "end of the part across the seam");
            AssertOnCurve(curve, parts[0], "inside part");
            AssertOnCurve(curve, parts[1], "part across the seam");
            Assert.AreEqual(curve.Length, parts[0].Length + parts[1].Length, 1e-6 * curve.Length, "the parts make up the whole curve");
            if (lower > 0.0 && upper < 1.0)
            {
                double distance = parts[1].DistanceTo(curve.StartPoint);
                Assert.IsTrue(distance < 1e-6, $"the part across the seam runs through the seam, distance {distance}");
            }
            Assert.IsFalse(((BSpline)parts[1]).IsPeriodic);
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void TrimmingAClampedClosedSplineAcrossTheSeam(bool rational)
        {
            BSpline original = Closed(rational);
            BSpline spline = (BSpline)original.Clone();
            ICurve curve = spline;
            GeoPoint from = curve.PointAt(0.8), to = curve.PointAt(0.3);

            curve.Trim(0.8, 0.3);

            AssertSamePoint(from, curve.StartPoint, "start");
            AssertSamePoint(to, curve.EndPoint, "end");
            AssertOnCurve(original, curve, "trimmed spline");
            Assert.IsTrue(curve.DistanceTo(((ICurve)original).StartPoint) < 1e-6, "it runs across the seam");
            Assert.IsFalse(curve.IsClosed);
            Assert.AreEqual(((ICurve)original).Length - TrimmedLength(original, 0.3, 0.8), curve.Length, 1e-6 * curve.Length,
                "the part across the seam is the rest of the curve");
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void TrimmingAPeriodicSplineAcrossTheSeam(bool planar)
        {
            // a planar spline keeps its nurbs helper in 2d; copying the part across the seam took only the 3d helpers, so
            // the trimmed planar spline kept its old helper and ended 18 units off
            double z = planar ? 0 : 3;
            BSpline original = BSpline.Construct();
            Assert.IsTrue(original.ThroughPoints(new[] { new GeoPoint(0, 0, 0), new GeoPoint(10, 5, z), new GeoPoint(20, 0, 0), new GeoPoint(10, -8, -z) }, 3, true));
            ICurve curve = ((ICurve)original).Clone();
            GeoPoint from = curve.PointAt(0.8), to = curve.PointAt(0.3);

            curve.Trim(0.8, 0.3);

            AssertSamePoint(from, curve.StartPoint, "start");
            AssertSamePoint(to, curve.EndPoint, "end");
            AssertOnCurve(original, curve, "trimmed spline");
            Assert.IsTrue(curve.DistanceTo(((ICurve)original).StartPoint) < 1e-6, "it runs across the seam");
        }

        private static double TrimmedLength(BSpline spline, double start, double end)
        {
            ICurve inside = ((ICurve)spline).Clone();
            inside.Trim(start, end);
            return inside.Length;
        }

        [TestMethod]
        public void TheRationalPartAcrossTheSeamStaysOnTheCircle()
        {
            // the weights of the two pieces are matched at the shared pole: a wrong weight there bends the arc off the circle
            ICurve[] parts = ((ICurve)NurbsCircle()).Split(0.1, 0.55);
            for (int i = 0; i <= 200; i++)
            {
                GeoPoint p = parts[1].PointAt(i / 200.0);
                Assert.AreEqual(50.0, p | GeoPoint.Origin, 1e-9, $"point {i} {p}");
            }
        }

        [TestMethod]
        public void AClampedClosedSplineMakesAFaceAndASolidOfRevolution()
        {
            BSpline spline = ClosedCubic();
            Face face = Face.MakeFace(new GeoObjectList(spline.Clone()));
            Assert.IsNotNull(face, "a face bounded by the closed spline");

            BSpline profile = (BSpline)spline.Clone();
            // upright in the xz-plane, between x = 200 and x = 400: away from the axis of rotation
            profile.Modify(ModOp.Translate(300, 0, 0) * ModOp.Rotate(GeoVector.XAxis, SweepAngle.ToLeft));
            Solid rotated = Make3D.Rotate(profile, new Axis(GeoPoint.Origin, GeoVector.ZAxis), SweepAngle.Full, 0, null) as Solid;
            Assert.IsNotNull(rotated, "rotating the closed contour gives a solid");
            Assert.AreEqual(0, rotated.Shells[0].OpenEdges.Length, "open edges");
        }
    }
}
