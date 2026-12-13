using CADability.Curve2D;
using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// Tests of <see cref="ProjectedCurve"/> on a periodic surface, where the uv values of a point are only defined up to
    /// whole periods. The curves are arcs of a horizontal circle at z = 5 on a cylinder of radius 10 around the z-axis,
    /// where u is the angle and v is z, so every point of the 2d curve is known exactly.
    /// </summary>
    [TestClass]
    public class ProjectedCurveTests
    {
        private static CylindricalSurface Cylinder()
        {
            return new CylindricalSurface(GeoPoint.Origin, 10 * GeoVector.XAxis, 10 * GeoVector.YAxis, GeoVector.ZAxis);
        }

        /// <summary>The arc at z = 5 from the angle <paramref name="start"/> through <paramref name="sweep"/>.</summary>
        private static Ellipse Arc(double start, double sweep)
        {
            Ellipse arc = Ellipse.Construct();
            arc.SetArcPlaneCenterRadiusAngles(new Plane(new GeoPoint(0, 0, 5), GeoVector.XAxis, GeoVector.YAxis), new GeoPoint(0, 0, 5), 10, start, sweep);
            return arc;
        }

        private static void AssertContinuous(ICurve2D c2d, double startU, double endU, string what)
        {
            Assert.AreEqual(startU, c2d.StartPoint.x, 1e-9, what + ": start");
            Assert.AreEqual(endU, c2d.EndPoint.x, 1e-9, what + ": end");
            double previous = c2d.PointAt(0.0).x;
            for (int i = 1; i <= 40; i++)
            {
                GeoPoint2D uv = c2d.PointAt(i / 40.0);
                Assert.AreEqual(5.0, uv.y, 1e-9, what + ": v");
                Assert.AreEqual(startU + (endU - startU) * i / 40.0, uv.x, 1e-6, what + ": u at " + (i / 40.0) + ", after " + previous);
                previous = uv.x;
            }
        }

        /// <summary>
        /// The curve lies in [pi, 2 pi], and the domain handed to it is [0, pi]. Every point used to be moved next to the
        /// center of that domain on its own, so the half beyond 3/2 pi jumped back by a period.
        /// </summary>
        [TestMethod]
        public void a_curve_beside_its_domain_runs_on_continuously()
        {
            ProjectedCurve c2d = new ProjectedCurve(Arc(Math.PI, Math.PI), Cylinder(), true, new BoundingRect(0, 0, Math.PI, 18));
            AssertContinuous(c2d, Math.PI, 2 * Math.PI, "arc from pi to 2 pi");
        }

        /// <summary>
        /// The curve is fixed to its periods when it is made. Setting the domain of the surface afterwards changes what
        /// PositionOf returns, but not where the curve is - Shell.GetOffsetParts moves the curves of a sphere and only then
        /// makes the face, which sets the domain.
        /// </summary>
        [TestMethod]
        public void the_curve_stays_where_it_is_when_the_domain_of_the_surface_is_set_later()
        {
            CylindricalSurface cylinder = Cylinder();
            ProjectedCurve c2d = new ProjectedCurve(Arc(Math.PI / 2, Math.PI / 2), cylinder, true, BoundingRect.EmptyBoundingRect);
            c2d.Move(-2 * Math.PI, 0);
            AssertContinuous(c2d, Math.PI / 2 - 2 * Math.PI, Math.PI - 2 * Math.PI, "moved by a period");
            cylinder.Domain = new BoundingRect(2 * Math.PI, 0, 4 * Math.PI, 18);
            c2d.Reverse();
            c2d.Reverse(); // computes the curve anew
            AssertContinuous(c2d, Math.PI / 2 - 2 * Math.PI, Math.PI - 2 * Math.PI, "after the domain was set");
        }

        /// <summary>
        /// The curve runs through u = 2 pi, and a point on it is given a period earlier, as a face whose domain is [0, 2 pi]
        /// gives it. Found in 2d it was not on the curve; BooleanOperation then lost the intersection and a union of a
        /// cone and a ball fell apart into the two operands (OffsetQuadricSurfaces).
        /// </summary>
        [TestMethod]
        public void a_point_given_in_another_period_is_found_on_the_curve()
        {
            ProjectedCurve c2d = new ProjectedCurve(Arc(1.5 * Math.PI, Math.PI), Cylinder(), true, BoundingRect.EmptyBoundingRect);
            AssertContinuous(c2d, 1.5 * Math.PI, 2.5 * Math.PI, "arc through 2 pi");
            Assert.AreEqual(0.75, c2d.PositionOf(new GeoPoint2D(0.25 * Math.PI, 5)), 1e-9, "the point at 9/4 pi, given as 1/4 pi");
        }

        [TestMethod]
        public void reversed_and_trimmed_curves_stay_in_the_same_periods()
        {
            ProjectedCurve c2d = new ProjectedCurve(Arc(1.5 * Math.PI, Math.PI), Cylinder(), true, BoundingRect.EmptyBoundingRect);
            c2d.Move(2 * Math.PI, 0);
            AssertContinuous(c2d, 3.5 * Math.PI, 4.5 * Math.PI, "moved by a period");
            ICurve2D piece = c2d.Trim(0.2, 0.6);
            AssertContinuous(piece, 3.7 * Math.PI, 4.1 * Math.PI, "a trimmed piece");
            ICurve2D[] parts = c2d.Split(0.5);
            AssertContinuous(parts[0], 3.5 * Math.PI, 4.0 * Math.PI, "the first part");
            AssertContinuous(parts[1], 4.0 * Math.PI, 4.5 * Math.PI, "the second part");
            c2d.Reverse();
            AssertContinuous(c2d, 4.5 * Math.PI, 3.5 * Math.PI, "reversed");
            AssertContinuous(c2d.Clone(), 4.5 * Math.PI, 3.5 * Math.PI, "a clone");
        }

        /// <summary>
        /// The STEP import and Edge.ReverseCurve3D reverse the 3d curve which a projected curve shares and then mark the
        /// projected curve as reversed: the 2d curve stays as it is. The anchor, a parameter of the 3d curve, has to follow,
        /// otherwise it names the point at the other end. For an arc ending at the seam that point is a whole period away
        /// from the anchor value, and moving the curve by one period moved it by two (a face of the battery holder in the
        /// FreeCAD library was not imported).
        /// </summary>
        [TestMethod]
        public void reversing_the_shared_3d_curve_keeps_the_curve_and_its_moves()
        {
            Ellipse arc = Arc(Math.PI, Math.PI); // from the angle pi to the seam at 2 pi
            ProjectedCurve c2d = new ProjectedCurve(arc, Cylinder(), true, BoundingRect.EmptyBoundingRect);
            GeoPoint2D start = c2d.StartPoint, end = c2d.EndPoint;
            (arc as ICurve).Reverse();
            c2d.IsReverse = true;
            Assert.AreEqual(start.x, c2d.StartPoint.x, 1e-9, "the start stays");
            Assert.AreEqual(end.x, c2d.EndPoint.x, 1e-9, "the end stays");
            double middle = c2d.PointAt(0.5).x;
            c2d.Move(-2.0 * Math.PI, 0.0);
            Assert.AreEqual(middle - 2.0 * Math.PI, c2d.PointAt(0.5).x, 1e-9, "moved by one period");
            c2d.Move(2.0 * Math.PI, 0.0);
            Assert.AreEqual(middle, c2d.PointAt(0.5).x, 1e-9, "and back");
        }

        /// <summary>
        /// A NURBS surface which is not periodic but has a pole: the triangle S(u,v) = (u(1-v), v, 0), whose poles at v = 1
        /// coincide. At the pole any u gives the same point, so PositionOf returns an arbitrary u there. A line from the
        /// base to the apex lies on u = 0.5 and has to end at (0.5, 1); it ended at another u, its approximation ran along
        /// the pole line and measuring its length took minutes (cup.step of the FreeCAD library).
        /// </summary>
        [TestMethod]
        public void a_curve_ending_at_the_pole_of_a_nurbs_surface_keeps_its_u()
        {
            GeoPoint[,] poles = new GeoPoint[,]
            {
                { new GeoPoint(0, 0, 0), new GeoPoint(0, 1, 0) },
                { new GeoPoint(1, 0, 0), new GeoPoint(0, 1, 0) },
            };
            NurbsSurface triangle = new NurbsSurface(poles, null, new double[] { 0, 1 }, new double[] { 0, 1 }, new int[] { 2, 2 }, new int[] { 2, 2 }, 1, 1, false, false);
            Assert.AreEqual(1, triangle.GetVSingularities().Length, "the pole at v = 1");
            Line toApex = Line.TwoPoints(new GeoPoint(0.5, 0, 0), new GeoPoint(0, 1, 0));
            foreach (bool forward in new[] { true, false })
            {
                ProjectedCurve c2d = new ProjectedCurve(toApex, triangle, forward, BoundingRect.EmptyBoundingRect);
                for (int i = 0; i <= 20; i++)
                {
                    GeoPoint2D uv = c2d.PointAt(i / 20.0);
                    Assert.AreEqual(0.5, uv.x, 1e-6, $"u at {i / 20.0}, forward {forward}");
                }
                Assert.AreEqual(1.0, c2d.Length, 1e-6, "the length in uv: from v = 0 to v = 1");
            }
        }
    }
}
