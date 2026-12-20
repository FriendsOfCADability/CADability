using System;
using System.Collections.Generic;
using CADability.Curve2D;

namespace CADability.Tests
{
    /// <summary>
    /// <c>ICurve2D.TryPointDeriv2At</c> returns the point and the first and second derivative of <c>PointAt</c> by the
    /// position (0 to 1). Three curves did not:
    /// <list type="bullet">
    /// <item><c>Path2D</c> returned false with the origin as point and null vectors.</item>
    /// <item><c>Polyline2D</c> had no implementation of its own: the base returned point and direction, but false.</item>
    /// <item><c>EllipseArc2D</c> inherited the implementation of the full ellipse and returned true with the point and
    /// the derivatives of another position (the position running once around the ellipse).</item>
    /// </list>
    /// The derivatives are compared with finite differences of <c>PointAt</c>.
    /// </summary>
    [TestClass]
    public class Path2DPolyline2DDeriv2Tests
    {
        private const double h = 1e-4;

        /// <summary>A curve which does not know its second derivative and sets nothing when asked for it.</summary>
        private class NoSecondDerivative : BSpline2D
        {
            public NoSecondDerivative(GeoPoint2D[] throughPoints) : base(throughPoints, 3, false) { }
            public override bool TryPointDeriv2At(double position, out GeoPoint2D point, out GeoVector2D deriv1, out GeoVector2D deriv2)
            {
                point = GeoPoint2D.Origin;
                deriv1 = deriv2 = GeoVector2D.NullVector;
                return false;
            }
        }

        private static ICurve2D MakeCurve(string name)
        {
            Line2D shortLine = new Line2D(new GeoPoint2D(0, 0), new GeoPoint2D(1, 0));
            switch (name)
            {
                case "path line arc": // joint at 0.5
                    return new Path2D(new ICurve2D[] { shortLine, new Arc2D(new GeoPoint2D(1, 2), 2, new GeoPoint2D(1, 0), new GeoPoint2D(3, 2), true) });
                case "path mixed": // joints at 0.2, 0.4, 0.6 and 0.8, a vertex of the polyline inside at (3 + 3/7) / 5
                    return new Path2D(new ICurve2D[] { shortLine,
                        new Arc2D(new GeoPoint2D(3, 0), 2, new GeoPoint2D(1, 0), new GeoPoint2D(5, 0), false),
                        new Line2D(new GeoPoint2D(5, 0), new GeoPoint2D(5, -12)),
                        new Polyline2D(new GeoPoint2D[] { new GeoPoint2D(5, -12), new GeoPoint2D(8, -12), new GeoPoint2D(8, -8) }),
                        EllipseArc2D.Create(new GeoPoint2D(8, -7), new GeoVector2D(2, 0), new GeoVector2D(0, 1), new GeoPoint2D(8, -8), new GeoPoint2D(10, -7), true) });
                case "polyline": // segments of the lengths 2, 3 and 5: vertices at 0.2 and 0.5
                    return new Polyline2D(new GeoPoint2D[] { new GeoPoint2D(0, 0), new GeoPoint2D(2, 0), new GeoPoint2D(2, 3), new GeoPoint2D(6, 6) });
                case "ellipse arc":
                    return EllipseArc2D.Create(new GeoPoint2D(1, 2), new GeoVector2D(4, 0), new GeoVector2D(0, 1), new GeoPoint2D(5, 2), new GeoPoint2D(1, 3), true);
                case "ellipse arc clockwise": // with axes which are not parallel to the coordinate axes
                    return EllipseArc2D.Create(new GeoPoint2D(1, 2), new GeoVector2D(4, 4), new GeoVector2D(-1, 1), new GeoPoint2D(0, 3), new GeoPoint2D(5, 6), false);
                default: throw new ArgumentException(name);
            }
        }

        private static void AssertClose(string what, GeoVector2D expected, GeoVector2D actual, double tolerance)
        {
            Assert.IsTrue((expected - actual).Length <= tolerance * Math.Max(1.0, expected.Length), $"{what}: ({actual.x}, {actual.y}) instead of ({expected.x}, {expected.y})");
        }

        [TestMethod]
        [DataRow("path line arc", 0.0013)]
        [DataRow("path line arc", 0.25)]
        [DataRow("path line arc", 0.499)] // right before the joint
        [DataRow("path line arc", 0.501)] // right behind it
        [DataRow("path line arc", 0.8)]
        [DataRow("path line arc", 0.9987)]
        [DataRow("path mixed", 0.1)]
        [DataRow("path mixed", 0.199)]
        [DataRow("path mixed", 0.201)]
        [DataRow("path mixed", 0.33)]
        [DataRow("path mixed", 0.399)]
        [DataRow("path mixed", 0.47)]
        [DataRow("path mixed", 0.65)] // on the first segment of the polyline in the path
        [DataRow("path mixed", 0.75)] // on its second segment
        [DataRow("path mixed", 0.801)]
        [DataRow("path mixed", 0.93)]
        [DataRow("polyline", 0.1)]
        [DataRow("polyline", 0.199)]
        [DataRow("polyline", 0.201)]
        [DataRow("polyline", 0.35)]
        [DataRow("polyline", 0.499)]
        [DataRow("polyline", 0.501)]
        [DataRow("polyline", 0.9)]
        [DataRow("ellipse arc", 0.0013)]
        [DataRow("ellipse arc", 0.3)]
        [DataRow("ellipse arc", 0.9987)]
        [DataRow("ellipse arc clockwise", 0.0013)]
        [DataRow("ellipse arc clockwise", 0.3)]
        [DataRow("ellipse arc clockwise", 0.9987)]
        public void TheDerivativesAreThoseOfPointAt(string name, double position)
        {
            ICurve2D curve = MakeCurve(name);
            Assert.IsTrue(curve.TryPointDeriv2At(position, out GeoPoint2D point, out GeoVector2D deriv1, out GeoVector2D deriv2), "the second derivative is available");
            GeoPoint2D before = curve.PointAt(position - h);
            GeoPoint2D here = curve.PointAt(position);
            GeoPoint2D behind = curve.PointAt(position + h);
            Assert.IsTrue((point | here) < 1e-12, $"point: {point} instead of {here}");
            AssertClose("first derivative", (1.0 / (2 * h)) * (behind - before), deriv1, 1e-5);
            AssertClose("second derivative", (1.0 / (h * h)) * ((behind - here) - (here - before)), deriv2, 1e-4);
        }

        /// <summary>
        /// At a joint of a path and at a vertex of a polyline the values of the following segment are returned, at the end
        /// those of the last segment, as <c>PointAt</c> and <c>DirectionAt</c> do.
        /// </summary>
        [TestMethod]
        [DataRow("path line arc", 0.5, 1e-7)]
        [DataRow("path line arc", 1.0, -1e-7)]
        [DataRow("path mixed", 0.2, 1e-7)]
        [DataRow("path mixed", 0.4, 1e-7)]
        [DataRow("path mixed", 0.6, 1e-7)]
        [DataRow("path mixed", 0.8, 1e-7)]
        [DataRow("path mixed", 1.0, -1e-7)]
        [DataRow("polyline", 0.2, 1e-7)]
        [DataRow("polyline", 0.5, 1e-7)]
        [DataRow("polyline", 1.0, -1e-7)]
        public void AtACornerTheFollowingSegmentIsUsed(string name, double corner, double toTheSegment)
        {
            ICurve2D curve = MakeCurve(name);
            Assert.IsTrue(curve.TryPointDeriv2At(corner, out GeoPoint2D point, out GeoVector2D deriv1, out GeoVector2D deriv2), "the second derivative is available");
            Assert.IsTrue(curve.TryPointDeriv2At(corner + toTheSegment, out GeoPoint2D _, out GeoVector2D expected1, out GeoVector2D expected2));
            Assert.IsTrue(expected1.Length > 0.1, "the test compares with a real derivative");
            Assert.IsTrue((point | curve.PointAt(corner)) < 1e-12, $"point: {point} instead of {curve.PointAt(corner)}");
            AssertClose("first derivative", expected1, deriv1, 1e-5);
            AssertClose("second derivative", expected2, deriv2, 1e-5);
            if (name != "path mixed" || corner < 0.8) // DirectionAt of an EllipseArc2D is not the derivative by the position
            {
                AssertClose("DirectionAt", curve.DirectionAt(corner), deriv1, 1e-12);
            }
        }

        /// <summary>
        /// A segment which does not know its second derivative makes the path return false there, but with the point and
        /// the first derivative, as the base class of the 2d curves does.
        /// </summary>
        [TestMethod]
        public void ASegmentWithoutSecondDerivativeStillGivesPointAndDirection()
        {
            GeoPoint2D[] through = new GeoPoint2D[] { new GeoPoint2D(1, 0), new GeoPoint2D(2, 2), new GeoPoint2D(4, 3), new GeoPoint2D(7, 2), new GeoPoint2D(8, -1) };
            Path2D path = new Path2D(new ICurve2D[] { new Line2D(new GeoPoint2D(0, 0), new GeoPoint2D(1, 0)), new NoSecondDerivative(through) });
            Assert.IsTrue(path.TryPointDeriv2At(0.25, out GeoPoint2D _, out GeoVector2D _, out GeoVector2D _), "on the line");
            const double position = 0.7;
            Assert.IsFalse(path.TryPointDeriv2At(position, out GeoPoint2D point, out GeoVector2D deriv1, out GeoVector2D deriv2), "on the curve without second derivative");
            Assert.IsTrue((point | path.PointAt(position)) < 1e-12, $"point: {point} instead of {path.PointAt(position)}");
            AssertClose("first derivative", (1.0 / (2 * h)) * (path.PointAt(position + h) - path.PointAt(position - h)), deriv1, 1e-5);
            Assert.AreEqual(0.0, deriv2.Length, "no second derivative");
        }
    }
}
