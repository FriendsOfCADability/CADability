using CADability.GeoObject;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ShapeIt;
using System;
using System.Linq;

namespace CADability.Tests
{
    /// <summary>
    /// Tests for <see cref="DistanceCalculator.Calculate"/>: the connection between points, curves (axes as lines) and faces,
    /// as used for dimensioning and positioning.
    /// </summary>
    [TestClass]
    public class DistanceCalculatorTests
    {
        private const double tol = 1e-8;

        private static Face PlaneFace(GeoPoint location, GeoVector normal)
        {
            return Face.MakeFace(new PlaneSurface(new Plane(location, normal)), new BoundingRect(-10, -10, 10, 10));
        }

        private static Face CylinderFace(GeoPoint location, GeoVector axis, double radius)
        {
            GeoVector z = axis.Normalized;
            GeoVector x = z ^ GeoVector.XAxis;
            if (x.Length < 0.5) x = z ^ GeoVector.YAxis;
            x.Norm();
            GeoVector y = z ^ x;
            CylindricalSurface cs = new CylindricalSurface(location, radius * x, radius * y, z);
            return Face.MakeFace(cs, new BoundingRect(0, -10, 2 * Math.PI, 10));
        }

        private static Face SphereFace(GeoPoint center, double radius)
        {
            SphericalSurface ss = new SphericalSurface(center, radius * GeoVector.XAxis, radius * GeoVector.YAxis, radius * GeoVector.ZAxis);
            return Face.MakeFace(ss, new BoundingRect(0, -Math.PI / 2 + 0.1, 2 * Math.PI, Math.PI / 2 - 0.1));
        }

        private static Ellipse Circle(GeoPoint center, GeoVector normal, double radius)
        {
            Ellipse e = Ellipse.Construct();
            e.SetCirclePlaneCenterRadius(new Plane(center, normal), center, radius);
            return e;
        }

        private static void AssertPoint(GeoPoint expected, GeoPoint actual, string what)
        {
            Assert.IsTrue(actual.IsValid, what + " is invalid");
            Assert.AreEqual(0.0, expected | actual, tol, $"{what}: expected {expected}, got {actual}");
        }

        private static void AssertSameDirection(GeoVector expected, GeoVector actual, string what)
        {
            Assert.IsTrue(actual.IsValid(), what + " is invalid");
            Assert.IsTrue(Precision.SameDirection(expected, actual, false), $"{what}: expected {expected}, got {actual}");
        }

        [TestMethod]
        public void AxisParallelToPlane_FootPointAtPreferredPoint_FreeAlongAxis()
        {   // the axis of a hole and a side face of the solid
            Line axis = Line.TwoPoints(new GeoPoint(5, -20, 3), new GeoPoint(5, 20, 3));
            Face side = PlaneFace(GeoPoint.Origin, GeoVector.ZAxis);
            DistanceResult res = DistanceCalculator.Calculate(axis, side, GeoVector.Invalid, new GeoPoint(5, 2, 3));
            AssertPoint(new GeoPoint(5, 2, 3), res.StartPoint, "start on axis");
            AssertPoint(new GeoPoint(5, 2, 0), res.EndPoint, "end on plane");
            Assert.AreEqual(3.0, res.Length, tol);
            Assert.AreEqual(DistanceFreedom.Line, res.Freedom);
            AssertSameDirection(GeoVector.YAxis, res.FreedomDirection, "freedom");
            AssertSameDirection(-GeoVector.ZAxis, res.Direction, "direction");
        }

        [TestMethod]
        public void PlaneToAxis_ReversedOrder_StartsOnPlane()
        {
            Line axis = Line.TwoPoints(new GeoPoint(5, -20, 3), new GeoPoint(5, 20, 3));
            Face side = PlaneFace(GeoPoint.Origin, GeoVector.ZAxis);
            DistanceResult res = DistanceCalculator.Calculate(side, axis, GeoVector.Invalid, new GeoPoint(5, 2, 3));
            AssertPoint(new GeoPoint(5, 2, 0), res.StartPoint, "start on plane");
            AssertPoint(new GeoPoint(5, 2, 3), res.EndPoint, "end on axis");
            AssertSameDirection(GeoVector.ZAxis, res.Direction, "direction");
        }

        [TestMethod]
        public void AxisCrossingPlane_IsInvalid()
        {
            Line axis = Line.TwoPoints(new GeoPoint(0, 0, -5), new GeoPoint(1, 0, 5));
            Face side = PlaneFace(GeoPoint.Origin, GeoVector.ZAxis);
            Assert.IsFalse(DistanceCalculator.Calculate(axis, side, GeoVector.Invalid, GeoPoint.Invalid).IsValid);
        }

        [TestMethod]
        public void ParallelPlanes_ThroughPreferredPoint_FreeInPlane()
        {
            Face f1 = PlaneFace(GeoPoint.Origin, GeoVector.ZAxis);
            Face f2 = PlaneFace(new GeoPoint(0, 0, 7), -GeoVector.ZAxis);
            DistanceResult res = DistanceCalculator.Calculate(f1, f2, GeoVector.Invalid, new GeoPoint(1, 2, 5));
            AssertPoint(new GeoPoint(1, 2, 0), res.StartPoint, "start");
            AssertPoint(new GeoPoint(1, 2, 7), res.EndPoint, "end");
            Assert.AreEqual(DistanceFreedom.Plane, res.Freedom);
        }

        [TestMethod]
        public void InclinedPlanes_AreInvalid()
        {
            Face f1 = PlaneFace(GeoPoint.Origin, GeoVector.ZAxis);
            Face f2 = PlaneFace(new GeoPoint(0, 0, 7), new GeoVector(0, 1, 1));
            Assert.IsFalse(DistanceCalculator.Calculate(f1, f2, GeoVector.Invalid, GeoPoint.Invalid).IsValid);
        }

        [TestMethod]
        public void PlaneAndCylinder_NearSideByDefault_FarSideByPreferredPoint()
        {
            Face plane = PlaneFace(GeoPoint.Origin, GeoVector.XAxis);
            Face cyl = CylinderFace(new GeoPoint(10, 0, 0), GeoVector.ZAxis, 2);
            DistanceResult res = DistanceCalculator.Calculate(plane, cyl, GeoVector.Invalid, GeoPoint.Invalid);
            Assert.AreEqual(8.0, res.Length, tol);
            Assert.AreEqual(DistanceFreedom.Line, res.Freedom);
            AssertSameDirection(GeoVector.ZAxis, res.FreedomDirection, "freedom");

            res = DistanceCalculator.Calculate(plane, cyl, GeoVector.Invalid, new GeoPoint(12, 0, 1));
            AssertPoint(new GeoPoint(0, 0, 1), res.StartPoint, "start on plane");
            AssertPoint(new GeoPoint(12, 0, 1), res.EndPoint, "far side of cylinder");

            // reversed order: the cylinder comes first
            res = DistanceCalculator.Calculate(cyl, plane, GeoVector.Invalid, new GeoPoint(8, 0, 1));
            AssertPoint(new GeoPoint(8, 0, 1), res.StartPoint, "near side of cylinder");
            AssertPoint(new GeoPoint(0, 0, 1), res.EndPoint, "end on plane");
        }

        [TestMethod]
        public void ParallelCylinders_Gap()
        {   // two holes
            Face c1 = CylinderFace(GeoPoint.Origin, GeoVector.ZAxis, 1);
            Face c2 = CylinderFace(new GeoPoint(10, 0, 0), GeoVector.ZAxis, 2);
            DistanceResult res = DistanceCalculator.Calculate(c1, c2, GeoVector.Invalid, GeoPoint.Invalid);
            Assert.AreEqual(7.0, res.Length, tol);
            Assert.AreEqual(1.0, res.StartPoint.x, tol);
            Assert.AreEqual(8.0, res.EndPoint.x, tol);
            Assert.AreEqual(DistanceFreedom.Line, res.Freedom);
        }

        [TestMethod]
        public void CoaxialCylinders_DiameterAndWallThickness()
        {
            Face c1 = CylinderFace(GeoPoint.Origin, GeoVector.ZAxis, 3);
            Face c2 = CylinderFace(GeoPoint.Origin, GeoVector.ZAxis, 3);
            DistanceResult res = DistanceCalculator.Calculate(c1, c2, GeoVector.Invalid, new GeoPoint(0, 3, 1));
            Assert.AreEqual(6.0, res.Length, tol);
            AssertPoint(new GeoPoint(0, 3, 1), res.EndPoint, "diameter end at the preferred point");

            Face c3 = CylinderFace(GeoPoint.Origin, GeoVector.ZAxis, 5);
            res = DistanceCalculator.Calculate(c1, c3, GeoVector.Invalid, new GeoPoint(0, 3, 1));
            AssertPoint(new GeoPoint(0, 3, 1), res.StartPoint, "inner wall");
            AssertPoint(new GeoPoint(0, 5, 1), res.EndPoint, "outer wall");
        }

        [TestMethod]
        public void AxisParallelToCylinder()
        {
            Line axis = Line.TwoPoints(new GeoPoint(0, 0, -5), new GeoPoint(0, 0, 5));
            Face cyl = CylinderFace(new GeoPoint(10, 0, 0), GeoVector.ZAxis, 2);
            DistanceResult res = DistanceCalculator.Calculate(axis, cyl, GeoVector.Invalid, GeoPoint.Invalid);
            Assert.AreEqual(8.0, res.Length, tol);
            Assert.AreEqual(DistanceFreedom.Line, res.Freedom);
            res = DistanceCalculator.Calculate(axis, cyl, GeoVector.Invalid, new GeoPoint(12, 0, 1));
            AssertPoint(new GeoPoint(0, 0, 1), res.StartPoint, "on axis");
            AssertPoint(new GeoPoint(12, 0, 1), res.EndPoint, "far side");
        }

        [TestMethod]
        public void LineSkewToCylinder()
        {
            Line line = Line.TwoPoints(new GeoPoint(0, -5, 5), new GeoPoint(0, 5, 5));
            Face cyl = CylinderFace(GeoPoint.Origin, GeoVector.XAxis, 1);
            DistanceResult res = DistanceCalculator.Calculate(line, cyl, GeoVector.Invalid, GeoPoint.Invalid);
            AssertPoint(new GeoPoint(0, 0, 5), res.StartPoint, "on line");
            AssertPoint(new GeoPoint(0, 0, 1), res.EndPoint, "on cylinder");
            Assert.AreEqual(DistanceFreedom.None, res.Freedom);
        }

        [TestMethod]
        public void SphereAndPlane()
        {
            Face plane = PlaneFace(GeoPoint.Origin, GeoVector.ZAxis);
            Face sphere = SphereFace(new GeoPoint(1, 2, 10), 3);
            DistanceResult res = DistanceCalculator.Calculate(sphere, plane, GeoVector.Invalid, GeoPoint.Invalid);
            AssertPoint(new GeoPoint(1, 2, 7), res.StartPoint, "on sphere");
            AssertPoint(new GeoPoint(1, 2, 0), res.EndPoint, "on plane");
        }

        [TestMethod]
        public void PointToFaces()
        {
            GeoPoint p = new GeoPoint(3, 4, 5);
            DistanceResult res = DistanceCalculator.Calculate(p, PlaneFace(GeoPoint.Origin, GeoVector.ZAxis), GeoVector.Invalid, GeoPoint.Invalid);
            AssertPoint(new GeoPoint(3, 4, 0), res.EndPoint, "foot on plane");
            res = DistanceCalculator.Calculate(p, CylinderFace(GeoPoint.Origin, GeoVector.ZAxis, 1), GeoVector.Invalid, GeoPoint.Invalid);
            AssertPoint(new GeoPoint(0.6, 0.8, 5), res.EndPoint, "near side of cylinder");
            res = DistanceCalculator.Calculate(p, Line.TwoPoints(GeoPoint.Origin, new GeoPoint(1, 0, 0)), GeoVector.Invalid, GeoPoint.Invalid);
            AssertPoint(new GeoPoint(3, 0, 0), res.EndPoint, "foot on infinite line");
        }

        [TestMethod]
        public void AxisAndCircularEdge()
        {   // an axis parallel to the axis of a circular edge
            Line axis = Line.TwoPoints(new GeoPoint(10, 0, -5), new GeoPoint(10, 0, 5));
            Ellipse circle = Circle(GeoPoint.Origin, GeoVector.ZAxis, 3);
            DistanceResult res = DistanceCalculator.Calculate(circle, axis, GeoVector.Invalid, GeoPoint.Invalid);
            AssertPoint(new GeoPoint(3, 0, 0), res.StartPoint, "on circle");
            AssertPoint(new GeoPoint(10, 0, 0), res.EndPoint, "on axis");
        }

        [TestMethod]
        public void CircleToPerpendicularPlane()
        {
            Ellipse circle = Circle(new GeoPoint(0, 0, 10), GeoVector.YAxis, 3);
            Face plane = PlaneFace(GeoPoint.Origin, GeoVector.ZAxis);
            DistanceResult res = DistanceCalculator.Calculate(circle, plane, GeoVector.Invalid, GeoPoint.Invalid);
            AssertPoint(new GeoPoint(0, 0, 7), res.StartPoint, "lowest point of the circle");
            AssertPoint(new GeoPoint(0, 0, 0), res.EndPoint, "on plane");
        }

        [TestMethod]
        public void SkewAndParallelLines()
        {
            Line l1 = Line.TwoPoints(GeoPoint.Origin, new GeoPoint(1, 0, 0));
            Line l2 = Line.TwoPoints(new GeoPoint(0, 0, 4), new GeoPoint(0, 1, 4));
            DistanceResult res = DistanceCalculator.Calculate(l1, l2, GeoVector.Invalid, GeoPoint.Invalid);
            AssertPoint(GeoPoint.Origin, res.StartPoint, "on l1");
            AssertPoint(new GeoPoint(0, 0, 4), res.EndPoint, "on l2");

            Line l3 = Line.TwoPoints(new GeoPoint(0, 6, 0), new GeoPoint(1, 6, 0));
            res = DistanceCalculator.Calculate(l1, l3, GeoVector.Invalid, new GeoPoint(4, 3, 2));
            AssertPoint(new GeoPoint(4, 0, 0), res.StartPoint, "on l1");
            AssertPoint(new GeoPoint(4, 6, 0), res.EndPoint, "on l3");
            Assert.AreEqual(DistanceFreedom.Line, res.Freedom);
        }

        [TestMethod]
        public void GeneralCurves_Newton()
        {   // two circles in the same plane, side by side
            Ellipse c1 = Circle(GeoPoint.Origin, GeoVector.ZAxis, 1);
            Ellipse c2 = Circle(new GeoPoint(10, 0, 0), GeoVector.ZAxis, 2);
            DistanceResult res = DistanceCalculator.Calculate(c1, c2, GeoVector.Invalid, new GeoPoint(5, 0.1, 0));
            Assert.IsTrue(res.IsValid);
            Assert.AreEqual(7.0, res.Length, 1e-6);
        }

        [TestMethod]
        public void AlongDirection_ParallelEdges()
        {   // as used for MenuId.EdgeDistance
            Line l1 = Line.TwoPoints(GeoPoint.Origin, new GeoPoint(10, 0, 0));
            Line l2 = Line.TwoPoints(new GeoPoint(0, 5, 0), new GeoPoint(10, 5, 0));
            DistanceResult res = DistanceCalculator.Calculate(l1, l2, GeoVector.YAxis, new GeoPoint(3, 1, 0));
            AssertPoint(new GeoPoint(3, 0, 0), res.StartPoint, "start");
            AssertPoint(new GeoPoint(3, 5, 0), res.EndPoint, "end");
            Assert.AreEqual(DistanceFreedom.Plane, res.Freedom);
        }

        [TestMethod]
        public void AlongDirection_ArcExtremum_BothDimPointsValid()
        {   // there was a bug where the dimension end point was assigned to the start point
            Ellipse circle = Circle(GeoPoint.Origin, GeoVector.ZAxis, 2);
            Line line = Line.TwoPoints(new GeoPoint(-5, 10, 0), new GeoPoint(5, 10, 0));
            DistanceResult res = DistanceCalculator.Calculate(circle, line, GeoVector.YAxis, GeoPoint.Invalid);
            Assert.AreEqual(8.0, res.Length, 1e-6);
            AssertPoint(new GeoPoint(0, 2, 0), res.DimStartPoint, "extremum of the circle");
            Assert.IsTrue(res.DimEndPoint.IsValid);
        }

        [TestMethod]
        public void AlongDirection_CylinderExtremeLine()
        {   // gauge of a tube measured along the normal of the touched face
            Face inner = CylinderFace(GeoPoint.Origin, GeoVector.ZAxis, 3);
            Face outer = CylinderFace(GeoPoint.Origin, GeoVector.ZAxis, 5);
            DistanceResult res = DistanceCalculator.Calculate(inner, outer, GeoVector.XAxis, new GeoPoint(3, 0, 1));
            Assert.AreEqual(2.0, res.Length, tol);
        }

        [TestMethod]
        public void BRepObjects_VertexEdgeFace()
        {
            Solid box = Make3D.MakeBox(GeoPoint.Origin, 10 * GeoVector.XAxis, 10 * GeoVector.YAxis, 10 * GeoVector.ZAxis);
            Shell shell = box.Shells[0];
            Face top = shell.Faces.First(f => f.Surface is PlaneSurface ps && Math.Abs(ps.Location.z - 10) < tol);
            Vertex origin = shell.Vertices.First(v => (v.Position | GeoPoint.Origin) < tol);
            Edge bottomEdge = shell.Edges.First(e => e.Curve3D is Line l && Math.Abs(l.StartPoint.z) < tol && Math.Abs(l.EndPoint.z) < tol
                && Math.Abs(l.StartPoint.y) < tol && Math.Abs(l.EndPoint.y) < tol);
            DistanceResult res = DistanceCalculator.Calculate(origin, top, GeoVector.Invalid, GeoPoint.Invalid);
            AssertPoint(new GeoPoint(0, 0, 10), res.EndPoint, "vertex to top face");
            res = DistanceCalculator.Calculate(bottomEdge, top, GeoVector.Invalid, new GeoPoint(4, 0, 0));
            AssertPoint(new GeoPoint(4, 0, 0), res.StartPoint, "on edge");
            AssertPoint(new GeoPoint(4, 0, 10), res.EndPoint, "on top face");
            Assert.AreEqual(DistanceFreedom.Line, res.Freedom);
        }

        [TestMethod]
        public void UnsupportedObject_IsInvalid()
        {
            Assert.IsFalse(DistanceCalculator.Calculate("no geometry", GeoPoint.Origin, GeoVector.Invalid, GeoPoint.Invalid).IsValid);
        }
    }
}
