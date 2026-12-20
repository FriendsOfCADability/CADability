using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using CADability.Curve2D;

namespace CADability.Tests
{
    /// <summary>
    /// <c>ICurve2D.DirectionAt</c> is the derivative of <c>PointAt</c> by the position (0 to 1).
    /// <c>EllipseArc2D.DirectionAt</c> returned the derivative by the parametric angle instead: the factor |sweep| was
    /// missing ((-4, 0) instead of (-6.28, 0) at the end of a quarter of an ellipse with the axes 4 and 1), while
    /// <c>TryPointDeriv2At</c> of the same arc returned the derivative. The other conics are tested along with it.
    /// </summary>
    [TestClass]
    public class EllipseArc2DDirectionTests
    {
        private const double h = 1e-6;

        private static EllipseArc2D QuarterArc(bool counterClock)
        {
            // the quarter of the ellipse with the axes 4 and 1 between (4, 0) and (0, 1)
            GeoPoint2D onMajor = new GeoPoint2D(4, 0), onMinor = new GeoPoint2D(0, 1);
            return EllipseArc2D.Create(GeoPoint2D.Origin, new GeoVector2D(4, 0), new GeoVector2D(0, 1), counterClock ? onMajor : onMinor, counterClock ? onMinor : onMajor, counterClock);
        }

        private static ICurve2D MakeCurve(string name)
        {
            GeoPoint2D center = new GeoPoint2D(2, -1);
            GeoVector2D major = new GeoVector2D(3, 1), minor = new GeoVector2D(-0.5, 1.5); // perpendicular
            GeoPoint2D at(double a) => center + Math.Cos(a) * major + Math.Sin(a) * minor;
            ModOp2D reflection = new ModOp2D(1, 0, 0, 0, -1, 0); // at the x axis
            switch (name)
            {
                case "quarter ccw": return QuarterArc(true);
                case "quarter cw": return QuarterArc(false);
                case "arc ccw": return EllipseArc2D.Create(center, major, minor, at(0.3), at(2.9), true);
                case "arc cw": return EllipseArc2D.Create(center, major, minor, at(0.3), at(2.9), false); // the long way, 3.68
                case "arc short cw": return EllipseArc2D.Create(center, major, minor, at(2.9), at(2.5), false);
                case "arc long ccw": return EllipseArc2D.Create(center, major, minor, at(1.0), at(0.5), true); // 5.78
                case "arc oblique axes": return EllipseArc2D.Create(center, new GeoVector2D(3, 0), new GeoVector2D(1, 1), center + new GeoVector2D(3, 0), center + new GeoVector2D(1, 1), true);
                case "arc reversed": { ICurve2D res = MakeCurve("arc ccw"); res.Reverse(); return res; }
                case "arc reflected ccw": return MakeCurve("arc ccw").GetModified(reflection);
                case "arc reflected cw": return MakeCurve("arc cw").GetModified(reflection);
                case "arc trimmed": return MakeCurve("arc cw").Trim(0.2, 0.7);
                case "arc clone": return MakeCurve("arc cw").Clone();
                case "ellipse ccw": return new Ellipse2D(center, major, minor);
                case "ellipse cw": { ICurve2D res = new Ellipse2D(center, major, minor); res.Reverse(); return res; }
                case "ellipse reflected": return new Ellipse2D(center, major, minor).GetModified(reflection);
                case "ellipse cw reflected": return MakeCurve("ellipse cw").GetModified(reflection);
                case "circle arc ccw": return new Arc2D(center, 2, new Angle(0.4), new SweepAngle(2.2));
                case "circle arc cw": return new Arc2D(center, 2, new Angle(0.4), new SweepAngle(-4.1));
                case "circle ccw": return new Circle2D(center, 2);
                case "circle cw": { ICurve2D res = new Circle2D(center, 2); res.Reverse(); return res; }
                case "line": return new Line2D(new GeoPoint2D(1, 2), new GeoPoint2D(4, -3));
                default: throw new ArgumentException(name);
            }
        }

        private static void AssertClose(string what, GeoVector2D expected, GeoVector2D actual, double tolerance)
        {
            Assert.IsTrue((expected - actual).Length <= tolerance * Math.Max(1.0, expected.Length), $"{what}: ({actual.x}, {actual.y}) instead of ({expected.x}, {expected.y})");
        }

        [TestMethod]
        public void TheQuarterOfTheEllipseFromTheTodoEntry()
        {
            // the speed at the end of the minor axis is the major radius times the sweep, pi/2
            AssertClose("counterclockwise, at the end", new GeoVector2D(-2 * Math.PI, 0), QuarterArc(true).DirectionAt(1.0), 1e-12);
            AssertClose("clockwise, at the start", new GeoVector2D(2 * Math.PI, 0), QuarterArc(false).DirectionAt(0.0), 1e-12);
            AssertClose("counterclockwise, at the start", new GeoVector2D(0, Math.PI / 2), QuarterArc(true).DirectionAt(0.0), 1e-12);
            AssertClose("clockwise, at the end", new GeoVector2D(0, -Math.PI / 2), QuarterArc(false).DirectionAt(1.0), 1e-12);
        }

        [TestMethod]
        [DataRow("quarter ccw")]
        [DataRow("quarter cw")]
        [DataRow("arc ccw")]
        [DataRow("arc cw")]
        [DataRow("arc short cw")]
        [DataRow("arc long ccw")]
        [DataRow("arc oblique axes")]
        [DataRow("arc reversed")]
        [DataRow("arc reflected ccw")]
        [DataRow("arc reflected cw")]
        [DataRow("arc trimmed")]
        [DataRow("arc clone")]
        [DataRow("ellipse ccw")]
        [DataRow("ellipse cw")]
        [DataRow("ellipse reflected")]
        [DataRow("ellipse cw reflected")]
        [DataRow("circle arc ccw")]
        [DataRow("circle arc cw")]
        [DataRow("circle ccw")]
        [DataRow("circle cw")]
        [DataRow("line")]
        public void DirectionAtIsTheDerivativeOfPointAt(string name)
        {
            ICurve2D curve = MakeCurve(name);
            for (int i = 0; i <= 50; i++)
            {
                double u = i / 50.0;
                GeoVector2D numeric = (1.0 / (2 * h)) * (curve.PointAt(u + h) - curve.PointAt(u - h));
                AssertClose($"{name} at {u}", numeric, curve.DirectionAt(u), 1e-6);
            }
            Assert.IsTrue(Precision.SameNotOppositeDirection(curve.StartDirection, curve.DirectionAt(0.0), false), "start direction");
            Assert.IsTrue(Precision.SameNotOppositeDirection(curve.EndDirection, curve.DirectionAt(1.0), false), "end direction");
            Assert.IsTrue(Precision.SameNotOppositeDirection(curve.MiddleDirection, curve.DirectionAt(0.5), false), "middle direction");
        }

        /// <summary>
        /// <c>TryPointDeriv2At</c> and <c>TryPointDeriv3At</c> return the same point and first derivative as
        /// <c>PointAt</c> and <c>DirectionAt</c>, and their higher derivatives are the derivatives of those.
        /// </summary>
        [TestMethod]
        [DataRow("quarter ccw")]
        [DataRow("quarter cw")]
        [DataRow("arc ccw")]
        [DataRow("arc cw")]
        [DataRow("arc short cw")]
        [DataRow("arc long ccw")]
        [DataRow("arc oblique axes")]
        [DataRow("arc reversed")]
        [DataRow("arc reflected ccw")]
        [DataRow("arc reflected cw")]
        [DataRow("arc trimmed")]
        [DataRow("ellipse ccw")]
        [DataRow("ellipse cw")]
        [DataRow("ellipse reflected")]
        [DataRow("ellipse cw reflected")]
        [DataRow("circle arc ccw")]
        [DataRow("circle arc cw")]
        [DataRow("circle ccw")]
        [DataRow("circle cw")]
        public void TheHigherDerivativesAgreeWithDirectionAt(string name)
        {
            ICurve2D curve = MakeCurve(name);
            for (int i = 0; i <= 20; i++)
            {
                double u = i / 20.0;
                Assert.IsTrue(curve.TryPointDeriv2At(u, out GeoPoint2D point, out GeoVector2D deriv1, out GeoVector2D deriv2), "second derivative available");
                Assert.IsTrue((point | curve.PointAt(u)) < 1e-12, $"{name} at {u}: the point of TryPointDeriv2At");
                AssertClose($"{name} at {u}: first derivative of TryPointDeriv2At", curve.DirectionAt(u), deriv1, 1e-12);
                GeoVector2D numeric2 = (1.0 / (2 * h)) * (curve.DirectionAt(u + h) - curve.DirectionAt(u - h));
                AssertClose($"{name} at {u}: second derivative", numeric2, deriv2, 1e-6);
                if (curve is Ellipse2D ellipse)
                {   // TryPointDeriv3At is not part of ICurve2D
                    Assert.IsTrue(ellipse.TryPointDeriv3At(u, out GeoPoint2D point3, out GeoVector2D deriv31, out GeoVector2D deriv32, out GeoVector2D deriv33));
                    Assert.IsTrue((point3 | point) < 1e-12, $"{name} at {u}: the point of TryPointDeriv3At");
                    AssertClose($"{name} at {u}: first derivative of TryPointDeriv3At", deriv1, deriv31, 1e-12);
                    AssertClose($"{name} at {u}: second derivative of TryPointDeriv3At", deriv2, deriv32, 1e-12);
                    ellipse.TryPointDeriv2At(u + h, out _, out _, out GeoVector2D after);
                    ellipse.TryPointDeriv2At(u - h, out _, out _, out GeoVector2D before);
                    AssertClose($"{name} at {u}: third derivative", (1.0 / (2 * h)) * (after - before), deriv33, 1e-6);
                }
            }
        }
    }
}
