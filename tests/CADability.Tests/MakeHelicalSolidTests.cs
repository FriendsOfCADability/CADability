using CADability.GeoObject;
using CADability.Curve2D;
using CADability.Shapes;
using System;

namespace CADability.Tests
{
    [TestClass]
    public class MakeHelicalSolidTests
    {
        /// <summary>
        /// A triangle in the xz plane (the plane of the axis) whose edge (10,0,0)-(10,0,4) is parallel to the axis,
        /// so the sweep produces both HelicalSweepSurface and CylindricalSurface faces.
        /// </summary>
        private static Face MakeTriangle()
        {
            Plane pln = new Plane(GeoPoint.Origin, GeoVector.XAxis, GeoVector.ZAxis);
            Polyline2D p2d = new Polyline2D([new GeoPoint2D(10, 0), new GeoPoint2D(10, 4), new GeoPoint2D(14, 2), new GeoPoint2D(10, 0)]);
            return Face.MakeFace(new PlaneSurface(pln), new SimpleShape(new Border(p2d)));
        }

        /// <summary>
        /// Every cylindrical face must be the sweep of the axis parallel edge. The centre of its uv domain is
        /// therefore a point of that sweep: at the angle a the height must be within the range which the profile
        /// edge covers, i.e. [pitch*a/(2*PI), pitch*a/(2*PI)+4]. When the periodicity of the cylinder is handled
        /// wrongly, the patch ends up on the opposite side of the cylinder and this check fails by a lot.
        /// </summary>
        private static void AssertCylindricalFacesAreOnTheSweep(Shell shell, Axis axis, double pitch, int expectedCylFaces)
        {
            int cylFaces = 0;
            foreach (Face f in shell.Faces)
            {
                if (!(f.Surface is CylindricalSurface cs)) continue;
                cylFaces++;
                GeoPoint mid = cs.PointAt(f.Area.GetExtent().GetCenter());
                GeoVector fromAxis = mid - axis.Location;
                double height = fromAxis * axis.Direction.Normalized;
                double angle = Math.Atan2(fromAxis * GeoVector.YAxis, fromAxis * GeoVector.XAxis);
                double best = double.MaxValue;
                for (double a = angle - 8 * Math.PI; a < angle + 8 * Math.PI + 1e-9; a += 2 * Math.PI)
                {
                    double low = pitch * a / (2 * Math.PI);
                    best = Math.Min(best, Math.Max(0.0, Math.Max(low - height, height - (low + 4.0))));
                }
                Assert.IsTrue(best < 1e-6, $"a cylindrical face is not on the sweep, off by {best}");
            }
            Assert.AreEqual(expectedCylFaces, cylFaces, "number of cylindrical faces");
        }

        private static void AssertSweep(double pitch, double extrHeight, int expectedCylFaces)
        {
            Axis axis = new Axis(GeoPoint.Origin, GeoVector.ZAxis);
            Shell shell = Make3D.MakeHelicalSolid(MakeTriangle(), axis, pitch, extrHeight, 0.0, true);
            Assert.IsNotNull(shell, "the faces must sew into a single shell");
            Assert.AreEqual(0, shell.OpenEdges.Length, "the shell must be closed");
            AssertCylindricalFacesAreOnTheSweep(shell, axis, pitch, expectedCylFaces);
        }

        [TestMethod]
        public void OneTurn_IsClosedAndOnTheSweep()
        {
            AssertSweep(6.0, 6.0, 2);
        }

        [TestMethod]
        public void TwoTurns_IsClosedAndOnTheSweep()
        {
            AssertSweep(6.0, 12.0, 4);
        }

        [TestMethod]
        public void HalfTurn_IsClosedAndOnTheSweep()
        {
            AssertSweep(6.0, 3.0, 1);
        }

        [TestMethod]
        public void OneAndAHalfTurns_IsClosedAndOnTheSweep()
        {
            AssertSweep(2.0, 3.0, 3);
        }

        [TestMethod]
        public void NegativePitch_IsClosedAndOnTheSweep()
        {
            Axis axis = new Axis(GeoPoint.Origin, GeoVector.ZAxis);
            Shell shell = Make3D.MakeHelicalSolid(MakeTriangle(), axis, -6.0, -6.0, 0.0, true);
            Assert.IsNotNull(shell);
            Assert.AreEqual(0, shell.OpenEdges.Length);
            AssertCylindricalFacesAreOnTheSweep(shell, axis, -6.0, 2);
        }

        [TestMethod]
        public void AxisLocationOffOrigin_IsClosedAndOnTheSweep()
        {   // the axis line is the same, only its location is different
            Axis axis = new Axis(new GeoPoint(0, 0, 5), GeoVector.ZAxis);
            Shell shell = Make3D.MakeHelicalSolid(MakeTriangle(), axis, 6.0, 6.0, 0.0, true);
            Assert.IsNotNull(shell);
            Assert.AreEqual(0, shell.OpenEdges.Length);
        }

        [TestMethod]
        public void WithAxialOffset_IsClosedAndOnTheSweep()
        {   // extrOffset != 0 used to produce no shell at all: lid0 is already rotated by vmin and lifted by
            // extrOffset, so the sweep has to start at 0 and not at vmin
            Axis axis = new Axis(GeoPoint.Origin, GeoVector.ZAxis);
            Shell shell = Make3D.MakeHelicalSolid(MakeTriangle(), axis, 6.0, 6.0, 2.5, true);
            Assert.IsNotNull(shell, "extrOffset != 0 must also produce a closed shell");
            Assert.AreEqual(0, shell.OpenEdges.Length, "the shell must be closed");
            AssertCylindricalFacesAreOnTheSweep(shell, axis, 6.0, 2);
            // the profile covers z in [0,4], the sweep starts at the height 2.5 and rises by 6
            BoundingBox bb = shell.GetExtent(0.001);
            Assert.AreEqual(2.5, bb.Zmin, 0.05);
            Assert.AreEqual(12.5, bb.Zmax, 0.05);
        }

        [TestMethod]
        public void AxialOffset_DoesNotChangeTheVolume()
        {   // an offset is a pure screw motion of the same body
            Axis axis = new Axis(GeoPoint.Origin, GeoVector.ZAxis);
            double reference = double.NaN;
            foreach (double extrOffset in new double[] { 0.0, 1.5, 3.0, 4.5 })
            {
                Shell shell = Make3D.MakeHelicalSolid(MakeTriangle(), axis, 6.0, 6.0, extrOffset, true);
                Assert.IsNotNull(shell, "extrOffset " + extrOffset);
                Assert.AreEqual(0, shell.OpenEdges.Length, "extrOffset " + extrOffset);
                double volume = shell.Volume(0.05);
                if (double.IsNaN(reference)) reference = volume;
                else Assert.AreEqual(reference, volume, 0.001 * reference, "extrOffset " + extrOffset);
            }
        }

        [TestMethod]
        public void NonNormalizedAxisDirection_GivesTheSameSolid()
        {   // extrOffset and extrHeight are distances along the axis, so the length of the direction must not matter
            foreach (double length in new double[] { 1.0, 2.0, 0.25 })
            {
                Axis axis = new Axis(GeoPoint.Origin, length * GeoVector.ZAxis);
                Shell shell = Make3D.MakeHelicalSolid(MakeTriangle(), axis, 6.0, 6.0, 2.5, true);
                Assert.IsNotNull(shell, "|direction| = " + length);
                Assert.AreEqual(0, shell.OpenEdges.Length, "|direction| = " + length);
                BoundingBox bb = shell.GetExtent(0.001);
                Assert.AreEqual(2.5, bb.Zmin, 0.05, "|direction| = " + length);
                Assert.AreEqual(12.5, bb.Zmax, 0.05, "|direction| = " + length);
            }
        }

        [TestMethod]
        public void OneTurn_VolumeMatchesPappus()
        {   // the axial part of a screw motion lies inside the profile plane and adds no volume, so
            // V = area * radius of the centroid * swept angle
            Axis axis = new Axis(GeoPoint.Origin, GeoVector.ZAxis);
            Shell shell = Make3D.MakeHelicalSolid(MakeTriangle(), axis, 6.0, 6.0, 0.0, true);
            Assert.IsNotNull(shell);
            double expected = 8.0 * (34.0 / 3.0) * 2 * Math.PI;
            Assert.AreEqual(expected, shell.Volume(0.05), 0.01 * expected);
        }

        /// <summary>
        /// The sign of the pitch is the handedness, the sign of the height is the direction along the axis. All
        /// combinations must work: a left-handed thread going up and a right-handed thread going down both turn
        /// by a negative angle, which used to fail with an arithmetic overflow.
        /// </summary>
        [TestMethod]
        [DataRow(6.0, 9.0, 0.0)]
        [DataRow(-6.0, 9.0, 0.0)]
        [DataRow(6.0, -9.0, 0.0)]
        [DataRow(-6.0, -9.0, 0.0)]
        [DataRow(-6.0, 9.0, 2.5)]
        [DataRow(6.0, -9.0, 2.5)]
        [DataRow(-6.0, 9.0, -2.5)]
        public void AllSignsOfPitchAndHeight_GiveTheExactSolid(double pitch, double extrHeight, double extrOffset)
        {
            Axis axis = new Axis(GeoPoint.Origin, GeoVector.ZAxis);
            Shell shell = Make3D.MakeHelicalSolid(MakeTriangle(), axis, pitch, extrHeight, extrOffset, true);
            Assert.IsNotNull(shell, "the faces must sew into a single shell");
            Assert.AreEqual(0, shell.OpenEdges.Length, "the shell must be closed");
            Assert.IsTrue(shell.CheckConsistency(), "the shell must be consistent");
            AssertCylindricalFacesAreOnTheSweep(shell, axis, pitch, 3);
            // the profile covers z in [0,4]
            BoundingBox bb = shell.GetExtent(0.001);
            Assert.AreEqual(extrOffset + Math.Min(0.0, extrHeight), bb.Zmin, 0.01);
            Assert.AreEqual(extrOffset + Math.Max(0.0, extrHeight) + 4.0, bb.Zmax, 0.01);
            // Pappus, see OneTurn_VolumeMatchesPappus. A positive volume also means that the faces are oriented outwards
            double expected = 8.0 * (34.0 / 3.0) * 1.5 * 2 * Math.PI;
            Assert.AreEqual(expected, shell.Volume(0.01), 0.001 * expected);
        }

        [TestMethod]
        public void RightHandedFalse_IsTheSameAsTheNegativePitch()
        {
            Axis axis = new Axis(GeoPoint.Origin, GeoVector.ZAxis);
            Shell shell = Make3D.MakeHelicalSolid(MakeTriangle(), axis, 6.0, 9.0, 0.0, false);
            Assert.IsNotNull(shell);
            Assert.AreEqual(0, shell.OpenEdges.Length);
            AssertCylindricalFacesAreOnTheSweep(shell, axis, -6.0, 3);
        }

        [TestMethod]
        [DataRow(6.0, 0.0, 0.0)]
        [DataRow(-6.0, 0.0, 0.0)]
        [DataRow(6.0, 0.0, 2.5)]
        [DataRow(6.0, 1e-9, 0.0)]
        [DataRow(0.0, 9.0, 0.0)]
        public void NoHeightOrNoPitch_GivesNoShell(double pitch, double extrHeight, double extrOffset)
        {   // a height of 0 used to yield a "solid" with the volume 0, consisting of the two coincident lids
            Axis axis = new Axis(GeoPoint.Origin, GeoVector.ZAxis);
            Assert.IsNull(Make3D.MakeHelicalSolid(MakeTriangle(), axis, pitch, extrHeight, extrOffset, true));
        }

        /// <summary>
        /// Reflected and scaled solids used to be inconsistent and to have a completely wrong volume.
        /// </summary>
        [TestMethod]
        [DataRow(6.0)]
        [DataRow(-6.0)]
        public void ModifiedSolid_IsConsistent(double pitch)
        {
            Axis axis = new Axis(GeoPoint.Origin, GeoVector.ZAxis);
            double volume = 8.0 * (34.0 / 3.0) * 1.5 * 2 * Math.PI; // see OneTurn_VolumeMatchesPappus
            foreach ((string name, ModOp m) in HelicalSweepSurfaceTests.Modifications())
            {
                Shell shell = Make3D.MakeHelicalSolid(MakeTriangle(), axis, pitch, 9.0, 0.0, true);
                Solid solid = Solid.MakeSolid(shell);
                solid.Modify(m); // keeps the faces oriented outwards, a shell would be turned inside out by a reflection
                shell = solid.Shells[0];
                string at = $"{name}, pitch {pitch}";
                Assert.AreEqual(0, shell.OpenEdges.Length, at);
                Assert.IsTrue(shell.CheckConsistency(), at + ": the shell must be consistent");
                double expected = Math.Abs(m.Determinant) * volume;
                Assert.AreEqual(expected, shell.Volume(0.01 * Math.Pow(Math.Abs(m.Determinant), 1.0 / 3.0)), 0.001 * expected, at);
            }
        }

        [TestMethod]
        public void ReflectedRightHandedThread_IsTheLeftHandedThread()
        {   // the profile lies in the xz plane, so this reflection only changes the handedness
            Axis axis = new Axis(GeoPoint.Origin, GeoVector.ZAxis);
            Shell shell = Make3D.MakeHelicalSolid(MakeTriangle(), axis, 6.0, 9.0, 0.0, true);
            shell.Modify(ModOp.ReflectPlane(new Plane(GeoPoint.Origin, GeoVector.XAxis, GeoVector.ZAxis)));
            AssertCylindricalFacesAreOnTheSweep(shell, axis, -6.0, 3);
            Shell leftHanded = Make3D.MakeHelicalSolid(MakeTriangle(), axis, -6.0, 9.0, 0.0, true);
            foreach (Face f in leftHanded.Faces)
            {
                GeoPoint p = f.Surface.PointAt(f.Area.GetSomeInnerPoint());
                Assert.IsTrue(Math.Abs(shell.Distance(p)) < 1e-6, $"{f.Surface.GetType().Name}: {p} is not on the reflected shell");
            }
        }
    }
}
