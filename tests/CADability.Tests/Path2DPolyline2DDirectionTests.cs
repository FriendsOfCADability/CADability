using CADability.Curve2D;
using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// <c>ICurve2D.DirectionAt</c> is the derivative of <c>PointAt</c> by the position (0 to 1), not just a direction:
    /// <c>Line2D</c>, <c>Arc2D</c> and <c>BSpline2D</c> return it that way, and the Newton iterations on 2d curves and
    /// the surfaces built from 2d curves (<c>HelicalSurface.VDirection</c>) take its length as the speed of the point.
    /// Two curves did not:
    /// <list type="bullet">
    /// <item><c>Path2D.DirectionAt</c> returned the derivative by the position on the segment. A path of n segments
    /// runs through a segment while the position changes by 1/n, so the factor n was missing.</item>
    /// <item><c>Polyline2D.DirectionAt</c> returned the vector of the segment. The position on a <c>Polyline2D</c>
    /// runs by the length, so the derivative is the unit direction of the segment times the length of the whole
    /// polyline.</item>
    /// </list>
    /// </summary>
    [TestClass]
    public class Path2DPolyline2DDirectionTests
    {
        private const double h = 1e-6;

        private static ICurve2D MakeCurve(string name)
        {
            // segments of very different lengths: 1, 8, 3.16, 0.5
            Polyline2D polyline = new Polyline2D(new GeoPoint2D[] { new GeoPoint2D(0, 0), new GeoPoint2D(1, 0), new GeoPoint2D(1, 8), new GeoPoint2D(4, 9), new GeoPoint2D(4, 9.5) });
            Line2D shortLine = new Line2D(new GeoPoint2D(0, 0), new GeoPoint2D(1, 0));
            Arc2D arc = new Arc2D(new GeoPoint2D(3, 0), 2, new GeoPoint2D(1, 0), new GeoPoint2D(5, 0), false);
            Line2D longLine = new Line2D(new GeoPoint2D(5, 0), new GeoPoint2D(5, -12));
            Polyline2D inPath = new Polyline2D(new GeoPoint2D[] { new GeoPoint2D(5, -12), new GeoPoint2D(8, -12), new GeoPoint2D(8, -11.5) });
            switch (name)
            {
                case "polyline": return polyline;
                case "polyline single": return new Polyline2D(new GeoPoint2D[] { new GeoPoint2D(1, 2), new GeoPoint2D(4, 6) });
                case "path single": return new Path2D(new ICurve2D[] { arc });
                case "path two": return new Path2D(new ICurve2D[] { shortLine, arc });
                case "path mixed": return new Path2D(new ICurve2D[] { shortLine, arc, longLine, inPath });
                default: throw new ArgumentException(name);
            }
        }

        /// <summary>
        /// The positions where the direction jumps: the joints of the path, the vertices of the polyline (by length),
        /// and the vertices of a polyline inside of the path.
        /// </summary>
        private static List<double> Corners(ICurve2D curve)
        {
            List<double> res = new List<double>();
            if (curve is Polyline2D polyline)
            {
                double sum = 0.0;
                for (int i = 1; i < polyline.VertexCount - 1; i++)
                {
                    sum += polyline.GetVertex(i - 1) | polyline.GetVertex(i);
                    res.Add(sum / polyline.Length);
                }
            }
            else if (curve is Path2D path)
            {
                int n = path.SubCurvesCount;
                for (int i = 0; i < n; i++)
                {
                    if (i > 0) res.Add((double)i / n);
                    foreach (double inner in Corners(path.SubCurves[i])) res.Add((i + inner) / n);
                }
            }
            return res;
        }

        private static void AssertClose(string what, GeoVector2D expected, GeoVector2D actual, double tolerance)
        {
            Assert.IsTrue((expected - actual).Length <= tolerance * Math.Max(1.0, expected.Length), $"{what}: ({actual.x}, {actual.y}) instead of ({expected.x}, {expected.y})");
        }

        [TestMethod]
        [DataRow("polyline")]
        [DataRow("polyline single")]
        [DataRow("path single")]
        [DataRow("path two")]
        [DataRow("path mixed")]
        public void DirectionAtIsTheDerivativeOfPointAt(string name)
        {
            ICurve2D curve = MakeCurve(name);
            List<double> corners = Corners(curve);
            int tested = 0;
            for (int i = 0; i <= 200; i++)
            {
                double u = 0.0013 + i * (1.0 - 0.0026) / 200;
                if (corners.Exists(c => Math.Abs(c - u) < 2 * h)) continue; // the difference would span a corner
                GeoVector2D numeric = (1.0 / (2 * h)) * (curve.PointAt(u + h) - curve.PointAt(u - h));
                AssertClose($"{name} at {u}", numeric, curve.DirectionAt(u), 1e-6);
                tested++;
            }
            Assert.IsTrue(tested > 190, "almost all positions are tested");
        }

        [TestMethod]
        [DataRow("polyline")]
        [DataRow("path two")]
        [DataRow("path mixed")]
        public void DirectionAtACornerIsThatOfTheFollowingPart(string name)
        {
            ICurve2D curve = MakeCurve(name);
            List<double> corners = Corners(curve);
            Assert.IsTrue(corners.Count > 0, "fixture: the curve has corners");
            foreach (double c in corners)
            {
                // one sided differences on both sides: the two derivatives really differ, and the following one is returned.
                // The corner itself is not hit exactly by a position of a Polyline2D (a sum of lengths divided by the
                // length), so the direction is taken a little behind it.
                GeoVector2D before = (1.0 / h) * (curve.PointAt(c - h) - curve.PointAt(c - 2 * h));
                GeoVector2D after = (1.0 / h) * (curve.PointAt(c + 3 * h) - curve.PointAt(c + 2 * h));
                Assert.IsTrue((before - after).Length > 1e-3, $"fixture: {name} has a corner at {c}");
                AssertClose($"{name} behind the corner at {c}", after, curve.DirectionAt(c + 1e-9), 1e-4);
            }
            // at the ends: the first and the last part, with the same direction as StartDirection and EndDirection
            GeoVector2D atStart = (1.0 / h) * (curve.PointAt(h) - curve.PointAt(0.0));
            GeoVector2D atEnd = (1.0 / h) * (curve.PointAt(1.0) - curve.PointAt(1.0 - h));
            AssertClose($"{name} at the start", atStart, curve.DirectionAt(0.0), 1e-4);
            AssertClose($"{name} at the end", atEnd, curve.DirectionAt(1.0), 1e-4);
            Assert.IsTrue(Precision.SameNotOppositeDirection(curve.StartDirection, curve.DirectionAt(0.0), false), "start direction");
            Assert.IsTrue(Precision.SameNotOppositeDirection(curve.EndDirection, curve.DirectionAt(1.0), false), "end direction");
        }

        /// <summary>
        /// The base implementation of <c>TryPointDeriv2At</c> passes <c>DirectionAt</c> on as the first derivative, which
        /// it is now.
        /// </summary>
        [TestMethod]
        public void TryPointDeriv2AtOfAPolyline2DGivesTheDerivative()
        {
            ICurve2D curve = MakeCurve("polyline");
            foreach (double u in new double[] { 0.03, 0.3, 0.6, 0.93, 0.99 })
            {
                curve.TryPointDeriv2At(u, out GeoPoint2D point, out GeoVector2D deriv1, out GeoVector2D deriv2);
                GeoVector2D numeric = (1.0 / (2 * h)) * (curve.PointAt(u + h) - curve.PointAt(u - h));
                Assert.IsTrue((point | curve.PointAt(u)) < 1e-12, $"point at {u}");
                AssertClose($"first derivative at {u}", numeric, deriv1, 1e-6);
                Assert.IsTrue(deriv2.Length < 1e-12, $"second derivative at {u}");
            }
        }

        /// <summary>
        /// A surface made from a 2d curve: the profile of a <c>HelicalSurface</c> with corners is a <c>Polyline2D</c>
        /// or a <c>Path2D</c>, and <c>VDirection</c> is the derivative of the profile.
        /// </summary>
        [TestMethod]
        [DataRow("polyline")]
        [DataRow("path")]
        public void HelicalSurfaceWithCornersInTheProfileHasTheDerivativeOfItsPoints(string profile)
        {
            // in the plane y = 0, the axis is the z-axis
            GeoPoint[] vertices = new GeoPoint[] { new GeoPoint(2, 0, 0), new GeoPoint(3, 0, 0.2), new GeoPoint(3, 0, 4), new GeoPoint(5, 0, 4.5) };
            ICurve curve;
            if (profile == "polyline")
            {
                Polyline polyline = Polyline.Construct();
                polyline.SetPoints(vertices, false);
                curve = polyline;
            }
            else
            {
                Ellipse arc = Ellipse.Construct(); // a half circle from (5,0,4.5) to (5,0,8.5) in the plane y = 0
                arc.SetArcPlaneCenterRadiusAngles(new Plane(new GeoPoint(5, 0, 6.5), GeoVector.XAxis, GeoVector.ZAxis), new GeoPoint(5, 0, 6.5), 2, -Math.PI / 2, Math.PI);
                GeoObject.Path path = GeoObject.Path.Construct();
                path.Set(new ICurve[] { Line.TwoPoints(vertices[0], vertices[1]), Line.TwoPoints(vertices[1], vertices[2]), Line.TwoPoints(vertices[2], vertices[3]), arc });
                curve = path;
            }
            HelicalSurface surface = new HelicalSurface(curve, GeoPoint.Origin, GeoVector.ZAxis, 1.5, 0.0, 1.0);
            int tested = 0;
            for (int i = 0; i < 40; i++)
            {
                double v = 0.0123 + i * 0.0247;
                GeoPoint2D uv = new GeoPoint2D(0.7, v);
                GeoVector before = (1.0 / h) * (surface.PointAt(new GeoPoint2D(uv.x, v)) - surface.PointAt(new GeoPoint2D(uv.x, v - h)));
                GeoVector behind = (1.0 / h) * (surface.PointAt(new GeoPoint2D(uv.x, v + h)) - surface.PointAt(new GeoPoint2D(uv.x, v)));
                if ((before - behind).Length > 1e-3) continue; // a corner of the profile is too close
                GeoVector numeric = 0.5 * (before + behind);
                GeoVector analytic = surface.VDirection(uv);
                Assert.IsTrue((numeric - analytic).Length < 1e-5 * Math.Max(1.0, numeric.Length), $"{profile}, VDirection at v={v}: {analytic} instead of {numeric}");
                tested++;
            }
            Assert.IsTrue(tested > 30, "almost all positions are tested");
        }
    }
}
