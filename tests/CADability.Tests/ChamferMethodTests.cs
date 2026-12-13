using CADability;
using CADability.GeoObject;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace CADability.Tests
{
    /// <summary>
    /// Tests for the chamfer with an angle and a method (<see cref="CornerGeometry.ChamferMethod"/>), which the
    /// chamfer tool had before 1.10 and has again: the length on the first curve, the length of the chamfer or the
    /// distance along the bisector, each with an angle.
    /// </summary>
    [TestClass]
    public class ChamferMethodTests
    {
        // CornerGeometry.ChamferMethod and the overloads with a method are internal (added in a patch release), so the
        // tests reach them by reflection; this enum mirrors the internal one, ChamferMethodMirrorsTheInternalEnum checks it
        private enum Method { OnFirstCurve = 0, ChamferLength = 1, Bisector = 2 }

        private static readonly Type InternalMethod =
            typeof(CornerGeometry).GetNestedType("ChamferMethod", BindingFlags.NonPublic)!;

        private static bool TryComputeChamfer(ICurve curve1, ICurve curve2, GeoPoint pick, double size, Method method,
            Angle angle, Plane drawingPlane, out Line chamfer, out GeoPoint cornerPoint)
        {
            MethodInfo mi = typeof(CornerGeometry).GetMethod("TryComputeChamfer", BindingFlags.Static | BindingFlags.NonPublic, null,
                new[] { typeof(ICurve), typeof(ICurve), typeof(GeoPoint), typeof(double), InternalMethod, typeof(Angle), typeof(Plane),
                    typeof(Line).MakeByRefType(), typeof(GeoPoint).MakeByRefType() }, null)!;
            object?[] args = { curve1, curve2, pick, size, Enum.ToObject(InternalMethod, (int)method), angle, drawingPlane, null, null };
            bool ok = (bool)mi.Invoke(null, args)!;
            chamfer = (Line)args[7]!;
            cornerPoint = (GeoPoint)args[8]!;
            return ok;
        }

        private static List<ICurve> AllCorners(IReadOnlyList<ICurve> segments, bool closed, double size, Method method,
            Angle angle, Plane drawingPlane)
        {
            MethodInfo mi = typeof(CornerGeometry).GetMethod("AllCorners", BindingFlags.Static | BindingFlags.NonPublic, null,
                new[] { typeof(IReadOnlyList<ICurve>), typeof(bool), typeof(double), InternalMethod, typeof(Angle), typeof(Plane) }, null)!;
            return (List<ICurve>)mi.Invoke(null, new object[] { segments, closed, size, Enum.ToObject(InternalMethod, (int)method), angle, drawingPlane })!;
        }

        [TestMethod]
        public void ChamferMethodMirrorsTheInternalEnum()
        {
            CollectionAssert.AreEqual(Enum.GetNames(typeof(Method)), Enum.GetNames(InternalMethod), "names");
            foreach (string name in Enum.GetNames(typeof(Method)))
                Assert.AreEqual(Convert.ToInt32(Enum.Parse(typeof(Method), name)), Convert.ToInt32(Enum.Parse(InternalMethod, name)), name);
        }

        private static Line MakeLine(GeoPoint a, GeoPoint b)
        {
            Line l = Line.Construct();
            l.StartPoint = a;
            l.EndPoint = b;
            return l;
        }

        private static readonly GeoPoint Corner = new GeoPoint(10, 0, 0);
        // a right-angle corner at (10,0,0): the first leg runs back along -X, the second up along +Y
        private static Line FirstLeg() => MakeLine(new GeoPoint(0, 0, 0), Corner);
        private static Line SecondLeg() => MakeLine(Corner, new GeoPoint(10, 10, 0));
        private static readonly GeoPoint Pick = new GeoPoint(9, 1, 0);

        // the endpoint of the chamfer that lies on the given line
        private static GeoPoint EndOn(Line chamfer, Line leg)
        {
            double ds = Math.Abs(Geometry.DistPL(chamfer.StartPoint, leg.StartPoint, leg.EndPoint));
            double de = Math.Abs(Geometry.DistPL(chamfer.EndPoint, leg.StartPoint, leg.EndPoint));
            return ds <= de ? chamfer.StartPoint : chamfer.EndPoint;
        }

        // the angle in degrees between the chamfer and the leg, measured at the chamfer's endpoint on the leg
        private static double AngleAtLeg(Line chamfer, Line leg, GeoPoint corner)
        {
            GeoPoint onLeg = EndOn(chamfer, leg);
            GeoPoint other = Precision.IsEqual(onLeg, chamfer.StartPoint) ? chamfer.EndPoint : chamfer.StartPoint;
            GeoVector a = (other - onLeg).Normalized;
            GeoVector b = (corner - onLeg).Normalized;
            return Math.Acos(Math.Max(-1.0, Math.Min(1.0, a * b))) * 180.0 / Math.PI;
        }

        [TestMethod]
        public void OnFirstCurveAt45DegreesCutsBothLegsEqually()
        {
            Line a = FirstLeg(), b = SecondLeg();
            Assert.IsTrue(TryComputeChamfer(a, b, Pick, 3.0, Method.OnFirstCurve,
                new Angle(45.0 * Math.PI / 180.0), Plane.XYPlane, out Line chamfer, out GeoPoint corner), "should chamfer");
            Assert.IsTrue(Precision.IsEqual(corner, Corner), "corner should be the shared endpoint");
            Assert.AreEqual(3.0, EndOn(chamfer, a) | Corner, 1e-9, "length on the first leg");
            Assert.AreEqual(3.0, EndOn(chamfer, b) | Corner, 1e-9, "the 45° chamfer cuts the second leg equally");
            Assert.AreEqual(3.0 * Math.Sqrt(2.0), chamfer.Length, 1e-9, "chamfer length");
        }

        [TestMethod]
        public void OnFirstCurveAt30Degrees()
        {
            Line a = FirstLeg(), b = SecondLeg();
            Assert.IsTrue(TryComputeChamfer(a, b, Pick, 3.0, Method.OnFirstCurve,
                new Angle(30.0 * Math.PI / 180.0), Plane.XYPlane, out Line chamfer, out _), "should chamfer");
            Assert.AreEqual(3.0, EndOn(chamfer, a) | Corner, 1e-9, "length on the first leg");
            Assert.AreEqual(3.0 * Math.Tan(30.0 * Math.PI / 180.0), EndOn(chamfer, b) | Corner, 1e-9, "length on the second leg");
            Assert.AreEqual(30.0, AngleAtLeg(chamfer, a, Corner), 1e-7, "angle against the first leg");
        }

        [TestMethod]
        public void TheFirstCurveIsTheOneTheLengthRefersTo()
        {
            // the same corner with the curves swapped: now the length and the angle refer to the vertical leg
            Line a = FirstLeg(), b = SecondLeg();
            Assert.IsTrue(TryComputeChamfer(b, a, Pick, 3.0, Method.OnFirstCurve,
                new Angle(30.0 * Math.PI / 180.0), Plane.XYPlane, out Line chamfer, out _), "should chamfer");
            Assert.AreEqual(3.0, EndOn(chamfer, b) | Corner, 1e-9, "length on the first (vertical) leg");
            Assert.AreEqual(30.0, AngleAtLeg(chamfer, b, Corner), 1e-7, "angle against the first (vertical) leg");
        }

        [TestMethod]
        public void ChamferLengthWithAngle()
        {
            Line a = FirstLeg(), b = SecondLeg();
            Assert.IsTrue(TryComputeChamfer(a, b, Pick, 2.0, Method.ChamferLength,
                new Angle(60.0 * Math.PI / 180.0), Plane.XYPlane, out Line chamfer, out _), "should chamfer");
            Assert.AreEqual(2.0, chamfer.Length, 1e-9, "chamfer length");
            Assert.AreEqual(60.0, AngleAtLeg(chamfer, a, Corner), 1e-7, "angle against the first leg");
            Assert.AreEqual(1.0, EndOn(chamfer, a) | Corner, 1e-9, "cos 60° of the length on the first leg");
        }

        [TestMethod]
        public void ChamferLengthAtObtuseCornerIsSymmetricAtHalfTheOuterAngle()
        {
            // corner of 120° at the origin; the symmetric chamfer meets both legs at 30°
            Line a = MakeLine(new GeoPoint(10, 0, 0), GeoPoint.Origin);
            Line b = MakeLine(GeoPoint.Origin, new GeoPoint(10 * Math.Cos(2 * Math.PI / 3), 10 * Math.Sin(2 * Math.PI / 3), 0));
            Assert.IsTrue(TryComputeChamfer(a, b, new GeoPoint(0, 0.5, 0), 2.0, Method.ChamferLength,
                new Angle(30.0 * Math.PI / 180.0), Plane.XYPlane, out Line chamfer, out _), "should chamfer");
            Assert.AreEqual(2.0, chamfer.Length, 1e-9, "chamfer length");
            Assert.AreEqual(EndOn(chamfer, a) | GeoPoint.Origin, EndOn(chamfer, b) | GeoPoint.Origin, 1e-9, "both legs cut equally");
        }

        [TestMethod]
        public void BisectorWithoutAngleIsSymmetric()
        {
            Line a = FirstLeg(), b = SecondLeg();
            Assert.IsTrue(TryComputeChamfer(a, b, Pick, 2.0, Method.Bisector,
                new Angle(0.0), Plane.XYPlane, out Line chamfer, out _), "angle 0 is allowed along the bisector");
            Assert.AreEqual(2.0 * Math.Sqrt(2.0), EndOn(chamfer, a) | Corner, 1e-9, "first leg");
            Assert.AreEqual(2.0 * Math.Sqrt(2.0), EndOn(chamfer, b) | Corner, 1e-9, "second leg");
            Assert.AreEqual(2.0, Geometry.DistPL(Corner, chamfer.StartPoint, chamfer.EndPoint), 1e-9, "distance of the chamfer from the corner");
        }

        [TestMethod]
        public void BisectorWithAngleTiltsAgainstTheFirstCurve()
        {
            Line a = FirstLeg(), b = SecondLeg();
            GeoPoint onBisector = Corner + 2.0 * new GeoVector(-1, 1, 0).Normalized;
            Assert.IsTrue(TryComputeChamfer(a, b, Pick, 2.0, Method.Bisector,
                new Angle(10.0 * Math.PI / 180.0), Plane.XYPlane, out Line chamfer, out _), "should chamfer");
            Assert.AreEqual(55.0, AngleAtLeg(chamfer, a, Corner), 1e-7, "45° plus the tilt against the first leg");
            Assert.AreEqual(0.0, Geometry.DistPL(onBisector, chamfer.StartPoint, chamfer.EndPoint), 1e-9, "the chamfer passes the bisector point");

            // a negative tilt, entered as 350°, tilts the other way
            Assert.IsTrue(TryComputeChamfer(a, b, Pick, 2.0, Method.Bisector,
                new Angle(350.0 * Math.PI / 180.0), Plane.XYPlane, out Line tilted, out _), "should chamfer");
            Assert.AreEqual(35.0, AngleAtLeg(tilted, a, Corner), 1e-7, "45° minus the tilt against the first leg");
        }

        [TestMethod]
        public void AngleIsMeasuredOnTheInnerSideWhateverTheOrientation()
        {
            // the corner mirrored at the X axis turns the other way; the result must be the mirror image
            Line a = FirstLeg();
            Line b = MakeLine(Corner, new GeoPoint(10, -10, 0));
            Assert.IsTrue(TryComputeChamfer(a, b, new GeoPoint(9, -1, 0), 3.0, Method.OnFirstCurve,
                new Angle(30.0 * Math.PI / 180.0), Plane.XYPlane, out Line chamfer, out _), "should chamfer");
            Assert.AreEqual(3.0, EndOn(chamfer, a) | Corner, 1e-9, "length on the first leg");
            Assert.AreEqual(3.0 * Math.Tan(30.0 * Math.PI / 180.0), EndOn(chamfer, b) | Corner, 1e-9, "length on the second leg");

            // and the direction of the first curve does not matter either
            Line reversed = MakeLine(Corner, new GeoPoint(0, 0, 0));
            Assert.IsTrue(TryComputeChamfer(reversed, SecondLeg(), Pick, 3.0, Method.OnFirstCurve,
                new Angle(30.0 * Math.PI / 180.0), Plane.XYPlane, out Line fromReversed, out _), "should chamfer");
            Assert.AreEqual(3.0 * Math.Tan(30.0 * Math.PI / 180.0), EndOn(fromReversed, SecondLeg()) | Corner, 1e-9, "same chamfer");
        }

        [TestMethod]
        public void ImpossibleAnglesAreRejected()
        {
            Line a = FirstLeg(), b = SecondLeg();
            Assert.IsFalse(TryComputeChamfer(a, b, Pick, 3.0, Method.OnFirstCurve,
                new Angle(0.0), Plane.XYPlane, out _, out _), "angle 0 runs along the first curve");
            Assert.IsFalse(TryComputeChamfer(a, b, Pick, 3.0, Method.ChamferLength,
                new Angle(90.0 * Math.PI / 180.0), Plane.XYPlane, out _, out _), "at 90° the chamfer runs parallel to the second leg");
            Assert.IsFalse(TryComputeChamfer(a, b, Pick, 2.0, Method.Bisector,
                new Angle(50.0 * Math.PI / 180.0), Plane.XYPlane, out _, out _), "a tilt of 50° misses the first leg");
            Assert.IsFalse(TryComputeChamfer(a, b, Pick, 20.0, Method.ChamferLength,
                new Angle(45.0 * Math.PI / 180.0), Plane.XYPlane, out _, out _), "a chamfer longer than the legs does not fit");
        }

        [TestMethod]
        public void ChamferLengthWithArcAsFirstCurve()
        {
            // a quarter circle of radius 10 around (0,10,0) from (0,0,0) to (10,10,0), meeting a line from (10,10,0) to (20,10,0)
            Ellipse arc = Ellipse.Construct();
            arc.SetArcPlaneCenterRadiusAngles(Plane.XYPlane, new GeoPoint(0, 10, 0), 10.0, -Math.PI / 2, Math.PI / 2);
            Line line = MakeLine(new GeoPoint(10, 10, 0), new GeoPoint(20, 10, 0));
            GeoPoint corner = new GeoPoint(10, 10, 0);
            Assert.IsTrue(Precision.IsEqual(arc.EndPoint, corner), "test setup: the arc ends at the corner");
            Assert.IsTrue(TryComputeChamfer(arc, line, new GeoPoint(10.5, 9.5, 0), 2.0, Method.ChamferLength,
                new Angle(45.0 * Math.PI / 180.0), Plane.XYPlane, out Line chamfer, out _), "should chamfer");
            Assert.AreEqual(2.0, chamfer.Length, 1e-6, "chamfer length");
            GeoPoint onArc = chamfer.StartPoint.y < chamfer.EndPoint.y ? chamfer.StartPoint : chamfer.EndPoint; // the arc is below the line
            Assert.AreEqual(10.0, onArc | new GeoPoint(0, 10, 0), 1e-6, "one end lies on the arc");
            GeoPoint onLine = Precision.IsEqual(onArc, chamfer.StartPoint) ? chamfer.EndPoint : chamfer.StartPoint;
            Assert.AreEqual(10.0, onLine.y, 1e-6, "the other end lies on the line");
            Assert.IsTrue(onLine.x > 10.0 && onLine.x < 20.0, "within the line");
        }

        [TestMethod]
        public void AllCornersOfClosedSquareWithAngle()
        {
            List<ICurve> square = new List<ICurve>
            {
                MakeLine(new GeoPoint(0, 0, 0), new GeoPoint(10, 0, 0)),
                MakeLine(new GeoPoint(10, 0, 0), new GeoPoint(10, 10, 0)),
                MakeLine(new GeoPoint(10, 10, 0), new GeoPoint(0, 10, 0)),
                MakeLine(new GeoPoint(0, 10, 0), new GeoPoint(0, 0, 0)),
            };
            List<ICurve> parts = AllCorners(square, true, 2.0, Method.OnFirstCurve,
                new Angle(30.0 * Math.PI / 180.0), Plane.XYPlane);
            Assert.IsNotNull(parts, "all corners should chamfer");
            Assert.AreEqual(8, parts.Count, "four shortened sides and four chamfers");
            double expected = Math.Sqrt(4.0 + Math.Pow(2.0 * Math.Tan(30.0 * Math.PI / 180.0), 2));
            List<ICurve> sides = parts.Take(4).ToList();
            foreach (ICurve chamfer in parts.Skip(4))
                Assert.AreEqual(expected, chamfer.Length, 1e-9, "each chamfer has the legs 2 and 2·tan 30°");
            // each side is cut by 2 at its end (it is the first curve there) and by 2·tan 30° at its start
            foreach (ICurve side in sides)
                Assert.AreEqual(10.0 - 2.0 - 2.0 * Math.Tan(30.0 * Math.PI / 180.0), side.Length, 1e-9, "shortened side");
        }
    }
}
