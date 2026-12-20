using CADability.Attribute;
using CADability.Curve2D;
using CADability.GeoObject;
using CADability.Shapes;

namespace CADability.Tests
{
    /// <summary>
    /// Loops that advance by a step which comes from the user or from a file (<c>for (y = bottom; y &lt; top; y += distance)</c>)
    /// never end when the step is negative or lost in the value, and fill the memory when it is tiny compared to the
    /// range. Every test here has a timeout: without the checks in the kernel it does not return (or the process dies).
    /// </summary>
    [TestClass]
    public class EndlessLoopTests
    {
        private const int Timeout = 10000;
        private static readonly double w = Math.Sqrt(0.5);

        private static CompoundShape Square100() => new CompoundShape(new SimpleShape(Border.MakeRectangle(0, 100, 0, 100)));

        // ---- line hatch ----

        [TestMethod]
        [Timeout(Timeout)]
        [DataRow(-1.0)] // never left the loop
        [DataRow(-1e-300)]
        [DataRow(1e-20)] // lost in the coordinates: the loop did not advance
        [DataRow(1e-9)] // 1e11 lines
        [DataRow(0.0)]
        [DataRow(double.NaN)]
        [DataRow(double.NegativeInfinity)]
        public void HatchStyleLines_UnusableDistanceDrawsNothing(double distance)
        {
            HatchStyleLines style = new HatchStyleLines();
            style.LineDistance = distance;
            style.LineAngle = Angle.A45;
            GeoObjectList lines = style.GenerateContent(Square100(), Plane.XYPlane);
            Assert.AreEqual(0, lines.Count);
        }

        [TestMethod]
        [Timeout(Timeout)]
        public void HatchStyleLines_TooManyDirectionsDrawNothing()
        {
            HatchStyleLines style = new HatchStyleLines();
            style.LineDistance = 10.0;
            style.Number = int.MaxValue;
            style.Offset = SweepAngle.Deg(1);
            GeoObjectList lines = style.GenerateContent(Square100(), Plane.XYPlane);
            Assert.AreEqual(0, lines.Count);
        }

        [TestMethod]
        [Timeout(Timeout)]
        [DataRow(10.0, 9, 11)]
        [DataRow(0.01, 9999, 10001)] // dense, but still a hatch
        [DataRow(1000.0, 1, 1)] // wider than the shape: the line through the center
        [DataRow(double.PositiveInfinity, 0, 0)] // as before
        public void HatchStyleLines_OrdinaryDistanceIsDrawnAsBefore(double distance, int atLeast, int atMost)
        {
            HatchStyleLines style = new HatchStyleLines();
            style.LineDistance = distance;
            GeoObjectList lines = style.GenerateContent(Square100(), Plane.XYPlane);
            Assert.IsTrue(lines.Count >= atLeast && lines.Count <= atMost, $"{lines.Count} lines");
            for (int i = 0; i < lines.Count; i += Math.Max(1, lines.Count / 20))
            {
                Line line = (Line)lines[i];
                Assert.AreEqual(100.0, line.Length, 1e-9);
                Assert.AreEqual(line.StartPoint.y, line.EndPoint.y, 1e-9);
                if (lines.Count > 1) Assert.AreEqual(0.0, Math.IEEERemainder(line.StartPoint.y, distance), 1e-6, "one line passes through the center");
                else Assert.AreEqual(50.0, line.StartPoint.y, 1e-9);
            }
        }

        // ---- contour hatch ----

        [TestMethod]
        [Timeout(Timeout)]
        [DataRow(HatchStyleContour.ESpiralMode.Parallel, 0.0)] // the style as its constructor leaves it
        [DataRow(HatchStyleContour.ESpiralMode.Parallel, -1.0)]
        [DataRow(HatchStyleContour.ESpiralMode.Parallel, 1e-9)]
        [DataRow(HatchStyleContour.ESpiralMode.Parallel, double.NaN)]
        [DataRow(HatchStyleContour.ESpiralMode.RoundSpiral, 0.0)]
        [DataRow(HatchStyleContour.ESpiralMode.RoundSpiral, -1.0)]
        [DataRow(HatchStyleContour.ESpiralMode.RoundSpiral, 1e-9)]
        [DataRow(HatchStyleContour.ESpiralMode.ContourSpiral, 0.0)]
        [DataRow(HatchStyleContour.ESpiralMode.ContourSpiral, -1.0)]
        [DataRow(HatchStyleContour.ESpiralMode.ContourSpiral, 1e-9)]
        [DataRow(HatchStyleContour.ESpiralMode.ContourSpiralClosed, 0.0)]
        public void HatchStyleContour_UnusableDistanceDrawsNothing(HatchStyleContour.ESpiralMode mode, double distance)
        {
            HatchStyleContour style = new HatchStyleContour();
            style.SpiralMode = mode;
            style.LineDistance = distance;
            GeoObjectList contours = style.GenerateContent(Square100(), Plane.XYPlane);
            Assert.AreEqual(0, contours.Count);
        }

        [TestMethod]
        [Timeout(Timeout)]
        public void HatchStyleContour_NarrowStripIsMeasuredByItsWidth()
        {
            // 1e7 long and 10 wide with a distance of 1: 1e7 times the distance long, but only five contours
            HatchStyleContour style = new HatchStyleContour();
            style.LineDistance = 1.0;
            CompoundShape strip = new CompoundShape(new SimpleShape(Border.MakeRectangle(0, 1e7, 0, 10)));
            GeoObjectList contours = style.GenerateContent(strip, Plane.XYPlane);
            Assert.IsTrue(contours.Count >= 4 && contours.Count <= 5, $"{contours.Count} contours");
        }

        [TestMethod]
        [Timeout(Timeout)]
        [DataRow(HatchStyleContour.ESpiralMode.Parallel)]
        [DataRow(HatchStyleContour.ESpiralMode.RoundSpiral)]
        [DataRow(HatchStyleContour.ESpiralMode.ContourSpiral)]
        public void HatchStyleContour_OrdinaryDistanceIsDrawn(HatchStyleContour.ESpiralMode mode)
        {
            HatchStyleContour style = new HatchStyleContour();
            style.SpiralMode = mode;
            style.LineDistance = 10.0;
            GeoObjectList contours = style.GenerateContent(Square100(), Plane.XYPlane);
            Assert.IsTrue(contours.Count > 0);
        }

        // ---- NurbsSurface.Make3dCurve ----

        /// <summary>A NURBS sphere of radius 5: periodic in u with the period 4, v from 0 to 2.</summary>
        private static NurbsSurface NurbsSphere()
        {
            double r = 5;
            double[] x = { 0, r, r, r, 0 }, z = { -r, -r, 0, r, r }, wv = { 1, w, 1, w, 1 };
            double[] cx = { 1, 1, 0, -1, -1, -1, 0, 1, 1 };
            double[] cy = { 0, 1, 1, 1, 0, -1, -1, -1, 0 };
            double[] wu = { 1, w, 1, w, 1, w, 1, w, 1 };
            GeoPoint[,] poles = new GeoPoint[9, x.Length];
            double[,] weights = new double[9, x.Length];
            for (int i = 0; i < 9; i++)
                for (int j = 0; j < x.Length; j++)
                {
                    poles[i, j] = new GeoPoint(cx[i] * x[j], cy[i] * x[j], z[j]);
                    weights[i, j] = wu[i] * wv[j];
                }
            return new NurbsSurface(poles, weights, new double[] { 0, 1, 2, 3, 4 }, new double[] { 0, 1, 2 }, new int[] { 3, 2, 2, 2, 3 }, new[] { 3, 2, 3 }, 2, 2, true, false);
        }

        /// <summary>
        /// A line of constant v one or two periods below the knots of a periodic NURBS surface: the loop that should
        /// have moved it up tested <c>xm &gt;</c> a second time, so the line was clamped to the first knot at both ends and
        /// the whole circle came back instead of the arc. The same line above the knots was always right.
        /// </summary>
        [TestMethod]
        [Timeout(Timeout)]
        [DataRow(-4.0, false)]
        [DataRow(-8.0, false)]
        [DataRow(4.0, false)]
        [DataRow(-4.0, true)]
        [DataRow(4.0, true)]
        public void NurbsSurface_Make3dCurveOfAHorizontalLineInAnotherPeriod(double shift, bool reverse)
        {
            NurbsSurface sphere = NurbsSphere();
            GeoPoint2D sp = new GeoPoint2D(0.5, 1.0), ep = new GeoPoint2D(1.5, 1.0); // a quarter of the equator
            if (reverse) (sp, ep) = (ep, sp);
            GeoVector2D offset = new GeoVector2D(shift, 0.0);
            ICurve near = sphere.Make3dCurve(new Line2D(sp, ep));
            ICurve far = sphere.Make3dCurve(new Line2D(sp + offset, ep + offset));
            Assert.IsNotNull(far);
            Assert.IsTrue((sphere.PointAt(sp) | near.StartPoint) < 1e-6 && (sphere.PointAt(ep) | near.EndPoint) < 1e-6);
            Assert.IsTrue((near.StartPoint | far.StartPoint) < 1e-6, "start point");
            Assert.IsTrue((near.EndPoint | far.EndPoint) < 1e-6, "end point");
            Assert.AreEqual(near.Length, far.Length, 1e-6, "a quarter of the equator, not all of it");
        }

        // ---- Face.Contains ----

        /// <summary>
        /// <see cref="Face.Contains(ref GeoPoint2D, bool)"/> brought the point near the face with a cast to int, which
        /// yields int.MinValue beyond 2^31 periods: from there the loop walked back period by period, or stayed where
        /// adding a period changes nothing.
        /// </summary>
        [TestMethod]
        [Timeout(Timeout)]
        [DataRow(-1e300, false)]
        [DataRow(1e300, false)]
        [DataRow(double.NegativeInfinity, false)]
        [DataRow(1.0 - 2.0 * Math.PI * 4294967296.0, true)] // 2^32 periods below, still resolved to 4e-6
        [DataRow(1.0 + 2.0 * Math.PI * 4294967296.0, true)]
        [DataRow(1.0 - 2.0 * Math.PI * 5.0, true)]
        [DataRow(1.0 + 2.0 * Math.PI * 5.0, true)]
        [DataRow(4.0 - 2.0 * Math.PI * 5.0, false)]
        public void Face_ContainsFarOutOfThePeriod(double u, bool expected)
        {
            CylindricalSurface cylinder = new CylindricalSurface(GeoPoint.Origin, 3.0 * GeoVector.XAxis, 3.0 * GeoVector.YAxis, GeoVector.ZAxis);
            Face face = Face.MakeFace(cylinder, new BoundingRect(0.5, 0.0, 2.0, 10.0));
            GeoPoint2D p = new GeoPoint2D(u, 5.0);
            Assert.AreEqual(expected, face.Contains(ref p, true));
            if (expected) Assert.AreEqual(1.0, p.x, 1e-4, "moved into the period of the face");
        }
    }
}
