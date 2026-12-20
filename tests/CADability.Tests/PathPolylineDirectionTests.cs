using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// <c>ICurve.DirectionAt</c> is the derivative of <c>PointAt</c> by the position (0 to 1), not just a direction:
    /// <c>Line</c>, <c>Ellipse</c> and <c>BSpline</c> return it that way, and the Newton iterations on curves and on
    /// the surfaces built from curves (<c>RuledSurface.UDirection</c>, <c>SurfaceOfLinearExtrusion</c>, the sweeps)
    /// take its length as the speed of the point. Two curves did not:
    /// <list type="bullet">
    /// <item><c>Path.DirectionAt</c> returned the derivative by the position on the segment. A path of n segments
    /// runs through a segment while the position changes by 1/n, so the factor n was missing
    /// (<c>Path.TryPointDeriv2At</c> had it).</item>
    /// <item><c>Polyline.DirectionAt</c> returned the unit direction of the segment times the length of the whole
    /// polyline, which is the derivative only when all segments have the same length.</item>
    /// </list>
    /// At a joint the derivative jumps. Both curves return the value of the following segment there, like
    /// <c>PointAt</c> evaluates the following segment, and that of the last segment at the end (position 1).
    /// </summary>
    [TestClass]
    public class PathPolylineDirectionTests
    {
        private const double h = 1e-6;

        private static Polyline MakePolyline(bool closed)
        {   // segments of very different lengths: 1, 8, 3, 0.5 (and 6.6.. to close)
            Polyline polyline = Polyline.Construct();
            polyline.SetPoints(new GeoPoint[] { new GeoPoint(0, 0, 0), new GeoPoint(1, 0, 0), new GeoPoint(1, 8, 0), new GeoPoint(4, 8, 1), new GeoPoint(4, 8.5, 1) }, closed);
            return polyline;
        }

        private static GeoObject.Path MakePath(string kind)
        {
            Ellipse arc = Ellipse.Construct(); // a half circle from (1,0,0) to (5,0,0), length 2*pi
            arc.SetArcPlaneCenterRadiusAngles(Plane.XYPlane, new GeoPoint(3, 0, 0), 2, Math.PI, -Math.PI);
            Line shortLine = Line.TwoPoints(new GeoPoint(0, 0, 0), new GeoPoint(1, 0, 0));
            Line longLine = Line.TwoPoints(new GeoPoint(5, 0, 0), new GeoPoint(5, -12, 3));
            BSpline spline = BSpline.Approximate(t => new GeoPoint(5 + 3 * t * t, -12 + Math.Sin(Math.PI * t), 3 + t), 1e-9);
            Polyline polyline = Polyline.Construct();
            polyline.SetPoints(new GeoPoint[] { new GeoPoint(8, -12, 4), new GeoPoint(8, -11, 4), new GeoPoint(2, -11, 4), new GeoPoint(2, -10.5, 5) }, false);
            Line closing = Line.TwoPoints(new GeoPoint(2, -10.5, 5), new GeoPoint(0, 0, 0));
            ICurve[] curves;
            switch (kind)
            {
                case "single": curves = new ICurve[] { arc }; break;
                case "two": curves = new ICurve[] { shortLine, arc }; break;
                case "mixed": curves = new ICurve[] { shortLine, arc, longLine, spline, polyline }; break;
                case "closed": curves = new ICurve[] { shortLine, arc, longLine, spline, polyline, closing }; break;
                default: throw new ArgumentException(kind);
            }
            int expected = curves.Length;
            GeoObject.Path path = GeoObject.Path.Construct();
            path.Set(curves);
            // a path may flatten curves it is given; the tests need the segments to be the curves above
            Assert.IsTrue(path.CurveCount >= expected, "fixture: all curves are in the path");
            Assert.AreEqual(kind == "closed", path.IsClosed, "fixture: closed");
            return path;
        }

        private static ICurve MakeCurve(string name)
        {
            switch (name)
            {
                case "polyline": return MakePolyline(false);
                case "closedPolyline": return MakePolyline(true);
                default: return MakePath(name);
            }
        }

        /// <summary>The positions where the derivative jumps: the joints between the segments.</summary>
        private static int Segments(ICurve curve)
        {
            if (curve is Polyline polyline) return polyline.IsClosed ? polyline.Vertices.Length : polyline.Vertices.Length - 1;
            return ((GeoObject.Path)curve).CurveCount;
        }

        private static void AssertDerivative(ICurve curve, double u, GeoVector expected, string where)
        {
            GeoVector actual = curve.DirectionAt(u);
            Assert.IsTrue((actual - expected).Length < 1e-4 * Math.Max(1.0, expected.Length), $"{where} u = {u}: DirectionAt is {actual} (length {actual.Length}), the difference quotient of PointAt is {expected} (length {expected.Length})");
        }

        [TestMethod]
        [DataRow("polyline")]
        [DataRow("closedPolyline")]
        [DataRow("single")]
        [DataRow("two")]
        [DataRow("mixed")]
        [DataRow("closed")]
        public void the_direction_is_the_derivative_of_the_point_inside_the_segments(string name)
        {
            ICurve curve = MakeCurve(name);
            int n = Segments(curve);
            for (int i = 0; i < n; i++)
            {
                foreach (double local in new double[] { 0.01, 0.3, 0.5, 0.77, 0.99 })
                {
                    double u = (i + local) / n;
                    GeoVector difference = (1.0 / (2 * h)) * (curve.PointAt(u + h) - curve.PointAt(u - h));
                    AssertDerivative(curve, u, difference, $"{name}, segment {i},");
                }
            }
        }

        /// <summary>
        /// At a joint the derivative is that of the following segment (the difference quotient to the right), at the
        /// end of the curve that of the last segment (the difference quotient to the left) - also for a closed curve,
        /// where position 1 is the same point as position 0, but not the same derivative.
        /// </summary>
        [TestMethod]
        [DataRow("polyline")]
        [DataRow("closedPolyline")]
        [DataRow("single")]
        [DataRow("two")]
        [DataRow("mixed")]
        [DataRow("closed")]
        public void a_joint_has_the_derivative_of_the_following_segment(string name)
        {
            ICurve curve = MakeCurve(name);
            int n = Segments(curve);
            for (int i = 0; i < n; i++)
            {
                // i / n itself may be a hair below the joint in floating point; (double)i / n * n floors to i for these n
                double u = (double)i / n;
                Assert.AreEqual(i, (int)Math.Floor(u * n), "fixture: the position is on the following segment");
                GeoVector right = (1.0 / (2 * h)) * (-3.0 * curve.PointAt(u).ToVector() + 4.0 * curve.PointAt(u + h).ToVector() - curve.PointAt(u + 2 * h).ToVector());
                AssertDerivative(curve, u, right, $"{name}, joint {i},");
            }
            GeoVector left = (1.0 / (2 * h)) * (3.0 * curve.PointAt(1.0).ToVector() - 4.0 * curve.PointAt(1.0 - h).ToVector() + curve.PointAt(1.0 - 2 * h).ToVector());
            AssertDerivative(curve, 1.0, left, $"{name}, end,");
        }

        /// <summary>The two derivatives of a path are the same vector: <c>TryPointDeriv2At</c> was scaled already.</summary>
        [TestMethod]
        [DataRow("two")]
        [DataRow("mixed")]
        public void the_direction_of_a_path_is_its_first_derivative(string name)
        {
            GeoObject.Path path = MakePath(name);
            for (int i = 0; i <= 40; i++)
            {
                double u = i / 40.0;
                if (!path.TryPointDeriv2At(u, out _, out GeoVector deriv, out _)) continue; // a segment without second derivative
                Assert.IsTrue((deriv - path.DirectionAt(u)).Length < 1e-9 * Math.Max(1.0, deriv.Length), $"u = {u}: DirectionAt is {path.DirectionAt(u)}, TryPointDeriv2At says {deriv}");
            }
        }

        /// <summary>
        /// What it is needed for: the u direction of a ruled surface is the derivative of its point by u, also when its
        /// curves are a path and a polyline.
        /// </summary>
        [TestMethod]
        [DataRow("mixed", "polyline")]
        [DataRow("two", "single")]
        [DataRow("polyline", "closedPolyline")]
        public void the_u_direction_of_a_ruled_surface_is_the_derivative_of_its_point(string first, string second)
        {
            ICurve c1 = MakeCurve(first);
            ICurve c2 = MakeCurve(second).CloneModified(ModOp.Translate(0, 0, 20));
            RuledSurface ruled = new RuledSurface(c1, c2);
            // positions that are no joint of either curve (4, 5, 2, 1 and 5 segments)
            foreach (double u in new double[] { 0.07, 0.13, 0.31, 0.43, 0.57, 0.69, 0.83, 0.97 })
            {
                foreach (double v in new double[] { 0.0, 0.35, 1.0 })
                {
                    GeoVector difference = (1.0 / (2 * h)) * (ruled.PointAt(new GeoPoint2D(u + h, v)) - ruled.PointAt(new GeoPoint2D(u - h, v)));
                    GeoVector actual = ruled.UDirection(new GeoPoint2D(u, v));
                    Assert.IsTrue((actual - difference).Length < 1e-4 * Math.Max(1.0, difference.Length), $"({u}, {v}): UDirection is {actual}, the difference quotient is {difference}");
                    ruled.DerivativeAt(new GeoPoint2D(u, v), out _, out GeoVector du, out _);
                    Assert.IsTrue((du - difference).Length < 1e-4 * Math.Max(1.0, difference.Length), $"({u}, {v}): DerivativeAt has {du}, the difference quotient is {difference}");
                }
            }
        }
    }
}
