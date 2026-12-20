using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using CADability.Curve2D;
using CADability.Shapes;

namespace CADability.Tests
{
    /// <summary>
    /// <c>Curves2D.TangentLines</c> and <c>Geometry.TangentCC</c>, which it is built on.
    /// <list type="bullet">
    /// <item><c>TangentCC</c> had the sign of the normal reversed: the points it returned were on the circles, but the
    /// lines through them were tangents only for the outer tangents of two circles with the same radius.</item>
    /// <item>The iteration for general curves replaces the curves by their osculating circles. It divided by the
    /// curvature, which is 0 on a line, a polyline and the straight segments of a path, took the inner tangents of
    /// the circles where it looked for an outer tangent and vice versa, and returned whatever points happened to lie
    /// on its first approximation of the tangent: the same point twice for two polylines, a point beside the arc for
    /// an arc and an ellipse, nothing for a path with straight segments.</item>
    /// </list>
    /// </summary>
    [TestClass]
    public class TangentLinesGeneralCurveTests
    {
        private static ICurve2D MakeCurve(string name)
        {
            GeoPoint2D c = new GeoPoint2D(10, 6);
            GeoVector2D major = new GeoVector2D(4, 0), minor = new GeoVector2D(0, 2);
            Arc2D arc = new Arc2D(GeoPoint2D.Origin, 2, new GeoPoint2D(2, 0), new GeoPoint2D(-2, 0), true); // the upper half
            switch (name)
            {
                case "ellipse": return new Ellipse2D(c, major, minor);
                case "far ellipse": return new Ellipse2D(new GeoPoint2D(30, 0), new GeoVector2D(3, 1), new GeoVector2D(-0.5, 1.5));
                case "overlapping ellipse": return new Ellipse2D(new GeoPoint2D(13, 7), new GeoVector2D(3, 1), new GeoVector2D(-0.5, 1.5));
                case "lower half ellipse": return EllipseArc2D.Create(c, major, minor, c + major, c - major, false);
                case "upper half ellipse": return EllipseArc2D.Create(new GeoPoint2D(30, 0), major, minor, new GeoPoint2D(26, 0), new GeoPoint2D(34, 0), false);
                case "arc": return arc;
                case "circle": return new Circle2D(c, 2);
                // a path with straight segments before and behind the arc
                case "path": return new Path2D(new ICurve2D[] { new Line2D(new GeoPoint2D(2, -5), new GeoPoint2D(2, 0)), arc, new Line2D(new GeoPoint2D(-2, 0), new GeoPoint2D(-2, -5)) });
                case "line": return new Line2D(new GeoPoint2D(0, 0), new GeoPoint2D(20, 0));
                case "other line": return new Line2D(new GeoPoint2D(0, -3), new GeoPoint2D(20, -5));
                case "touching line": return new Line2D(new GeoPoint2D(0, 4), new GeoPoint2D(20, 4)); // touches the ellipse at its lowest point
                case "polyline": return new Polyline2D(new GeoPoint2D[] { new GeoPoint2D(0, 0), new GeoPoint2D(5, 1), new GeoPoint2D(10, 0), new GeoPoint2D(20, 0) });
                case "other polyline": return new Polyline2D(new GeoPoint2D[] { new GeoPoint2D(0, -3), new GeoPoint2D(5, -2), new GeoPoint2D(10, -3) });
                case "path of lines": return new Path2D(new ICurve2D[] { new Line2D(new GeoPoint2D(0, 0), new GeoPoint2D(5, 1)), new Line2D(new GeoPoint2D(5, 1), new GeoPoint2D(10, 0)) });
                default: throw new ArgumentException(name);
            }
        }

        private static void AssertFinite(GeoPoint2D[] points)
        {
            Assert.AreEqual(0, points.Length % 2, "pairs of points");
            foreach (GeoPoint2D p in points) Assert.IsFalse(double.IsNaN(p.x) || double.IsNaN(p.y) || double.IsInfinity(p.x) || double.IsInfinity(p.y), "a point that is not a number");
        }

        /// <summary>
        /// Each pair of points is a line of some length between a point on the first and a point on the second curve
        /// (not on their extensions), with the direction of both curves there.
        /// </summary>
        private static void AssertTangentLines(string what, ICurve2D first, ICurve2D second, GeoPoint2D[] points)
        {
            AssertFinite(points);
            for (int i = 0; i < points.Length; i += 2)
            {
                GeoVector2D line = points[i + 1] - points[i];
                Assert.IsTrue(line.Length > 1e-3, $"{what}: the line has no length, ({points[i].x}, {points[i].y}) to ({points[i + 1].x}, {points[i + 1].y})");
                double pos1 = first.PositionOf(points[i]), pos2 = second.PositionOf(points[i + 1]);
                Assert.IsTrue(pos1 >= -1e-6 && pos1 <= 1 + 1e-6 && (first.PointAt(pos1) | points[i]) < 1e-6, $"{what}: ({points[i].x}, {points[i].y}) is not on the first curve");
                Assert.IsTrue(pos2 >= -1e-6 && pos2 <= 1 + 1e-6 && (second.PointAt(pos2) | points[i + 1]) < 1e-6, $"{what}: ({points[i + 1].x}, {points[i + 1].y}) is not on the second curve");
                double sin1 = GeoVector2D.Orientation(line.Normalized, first.DirectionAt(pos1).Normalized);
                double sin2 = GeoVector2D.Orientation(line.Normalized, second.DirectionAt(pos2).Normalized);
                Assert.IsTrue(Math.Abs(sin1) < 1e-4, $"{what}: not tangential to the first curve, sine {sin1}");
                Assert.IsTrue(Math.Abs(sin2) < 1e-4, $"{what}: not tangential to the second curve, sine {sin2}");
            }
        }

        [TestMethod]
        [DataRow(0.0, 0.0, 10.0, 30.0, 0.0, 5.0, 4)] // apart: two inner and two outer tangents
        [DataRow(0.0, 0.0, 5.0, 30.0, 0.0, 10.0, 4)]
        [DataRow(1.0, 2.0, 3.0, -7.0, 9.0, 3.0, 4)] // the same radius
        [DataRow(1.0, 2.0, 0.5, -3.0, -4.0, 6.0, 4)]
        [DataRow(0.0, 0.0, 10.0, 12.0, 0.0, 5.0, 2)] // intersecting: only the outer tangents
        [DataRow(0.0, 0.0, 10.0, 3.0, 4.0, 6.0, 2)]
        [DataRow(0.0, 0.0, 10.0, 2.0, 1.0, 5.0, 0)] // one inside of the other
        public void TangentCCReturnsTangents(double x1, double y1, double r1, double x2, double y2, double r2, int lines)
        {
            GeoPoint2D c1 = new GeoPoint2D(x1, y1), c2 = new GeoPoint2D(x2, y2);
            GeoPoint2D[] points = Geometry.TangentCC(c1, r1, c2, r2);
            AssertFinite(points);
            Assert.AreEqual(2 * lines, points.Length);
            for (int i = 0; i < points.Length; i += 2)
            {
                Assert.AreEqual(r1, points[i] | c1, 1e-9, "the first point is on the first circle");
                Assert.AreEqual(r2, points[i + 1] | c2, 1e-9, "the second point is on the second circle");
                GeoVector2D line = points[i + 1] - points[i];
                Assert.AreEqual(0.0, line * (points[i] - c1), 1e-9, $"line {i / 2} is perpendicular to the radius of the first circle");
                Assert.AreEqual(0.0, line * (points[i + 1] - c2), 1e-9, $"line {i / 2} is perpendicular to the radius of the second circle");
                // the inner tangents, which pass between the circles, come first when there are four lines
                bool inner = Geometry.OnLeftSide(c1, points[i], line) != Geometry.OnLeftSide(c2, points[i], line);
                Assert.AreEqual(lines == 4 && i < 4, inner, $"line {i / 2} is an inner tangent");
            }
            // and the same through TangentLines, also for arcs: the tangents of their circles
            Circle2D circle1 = new Circle2D(c1, r1), circle2 = new Circle2D(c2, r2);
            GeoPoint2D[] viaCurves = Curves2D.TangentLines(circle1, circle2);
            Assert.AreEqual(points.Length, viaCurves.Length);
            AssertTangentLines("circles", circle1, circle2, viaCurves);
        }

        /// <summary>
        /// The slot around two points with different radii is made from the outer tangents of the two circles: its
        /// lines and arcs join without a kink.
        /// </summary>
        [TestMethod]
        [DataRow(10.0, 5.0)]
        [DataRow(2.0, 7.0)]
        [DataRow(4.0, 4.0)]
        public void TheLongHoleWithTwoRadiiIsSmooth(double startRadius, double endRadius)
        {
            Border slot = Border.MakeLongHole(new GeoPoint2D(0, 0), new GeoPoint2D(30, 5), startRadius, endRadius);
            Assert.AreEqual(4, slot.Count);
            for (int i = 0; i < slot.Count; i++)
            {
                ICurve2D segment = slot[i], next = slot[(i + 1) % slot.Count];
                Assert.IsTrue((segment.EndPoint | next.StartPoint) < 1e-9, $"segment {i} is connected");
                double sine = GeoVector2D.Orientation(segment.EndDirection.Normalized, next.StartDirection.Normalized);
                Assert.AreEqual(0.0, sine, 1e-9, $"kink behind segment {i}");
                Assert.IsTrue(segment.EndDirection * next.StartDirection > 0, $"reversal behind segment {i}");
            }
        }

        [TestMethod]
        [DataRow("ellipse", "far ellipse")]
        [DataRow("ellipse", "overlapping ellipse")]
        [DataRow("arc", "ellipse")]
        [DataRow("ellipse", "arc")]
        [DataRow("lower half ellipse", "far ellipse")]
        [DataRow("lower half ellipse", "upper half ellipse")]
        [DataRow("path", "ellipse")]
        [DataRow("ellipse", "path")]
        [DataRow("path", "lower half ellipse")]
        [DataRow("path", "circle")]
        public void ATangentLineOfTwoCurvesIsFound(string firstName, string secondName)
        {
            ICurve2D first = MakeCurve(firstName), second = MakeCurve(secondName);
            GeoPoint2D[] points = Curves2D.TangentLines(first, second);
            Assert.IsTrue(points.Length >= 2, $"{firstName} and {secondName} have a common tangent");
            AssertTangentLines($"{firstName} and {secondName}", first, second, points);
        }

        /// <summary>
        /// A straight curve has no osculating circle. No line touches it and a curve beside it, and nothing may be
        /// returned that is not a tangent line: not a number, or the same point twice.
        /// </summary>
        [TestMethod]
        [DataRow("line", "ellipse")]
        [DataRow("ellipse", "line")]
        [DataRow("line", "other line")]
        [DataRow("line", "circle")]
        [DataRow("line", "lower half ellipse")]
        [DataRow("polyline", "ellipse")]
        [DataRow("ellipse", "polyline")]
        [DataRow("polyline", "lower half ellipse")]
        [DataRow("polyline", "other polyline")]
        [DataRow("path of lines", "ellipse")]
        [DataRow("path of lines", "other polyline")]
        public void StraightCurvesBesideACurveHaveNoTangentLine(string firstName, string secondName)
        {
            GeoPoint2D[] points = Curves2D.TangentLines(MakeCurve(firstName), MakeCurve(secondName));
            Assert.AreEqual(0, points.Length, $"{firstName} and {secondName}");
        }

        /// <summary>
        /// Straight curves on a common line, or a line that touches a curve: whatever is returned is a tangent line.
        /// (Two polylines with a common first segment gave the origin twice.)
        /// </summary>
        [TestMethod]
        [DataRow("polyline", "path of lines")]
        [DataRow("path of lines", "polyline")]
        [DataRow("touching line", "ellipse")]
        [DataRow("ellipse", "touching line")]
        [DataRow("touching line", "lower half ellipse")]
        public void StraightCurvesOnTheTangentGiveATangentLineOrNothing(string firstName, string secondName)
        {
            ICurve2D first = MakeCurve(firstName), second = MakeCurve(secondName);
            AssertTangentLines($"{firstName} and {secondName}", first, second, Curves2D.TangentLines(first, second));
        }
    }
}
