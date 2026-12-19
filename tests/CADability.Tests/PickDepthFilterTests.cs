using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// The kernel part of ShapeIt's PickDepthFilterTests (aab9d38): the depth for picking, <see cref="IGeoObject.Position"/>,
    /// of curves that have no own Position and use the tetrahedron hull of <see cref="GeneralCurve"/>. It used
    /// <c>Geometry.DistLLWrongPar2</c>, whose beam parameter has the wrong sign, so such curves behind other objects were
    /// regarded as in front. ShapeIt's tests of its PickDepthFilter, which is part of the ShapeIt application, are not taken
    /// over; <see cref="HelixBehindSolid_IsBehindTheTopFace"/> checks the depths that filter compares.
    /// </summary>
    [TestClass]
    public class PickDepthFilterTests
    {
        /// <summary>
        /// A helix with radius 5 around the z-axis, from z = <paramref name="z0"/> to z0 + 4 (two turns with pitch 2).
        /// Helical curves have no own Position and use the tetrahedron hull of <see cref="GeneralCurve"/>.
        /// </summary>
        private static HelicalCurve Helix(double z0)
        {
            return HelicalCurve.FromAxisStartPoint(new GeoPoint(0, 0, z0), GeoVector.ZAxis, new GeoPoint(5, 0, z0), 2.0, 2.0);
        }

        [TestMethod]
        public void HelixPosition_IsDepthAlongTheBeam()
        {
            HelicalCurve helix = Helix(0.0);
            // looking down at (5, 0): the closest point of the helix is the top end at z = 4
            double fromAbove = (helix as IGeoObject).Position(new GeoPoint(5, 0, 100), -GeoVector.ZAxis, 1e-3);
            Assert.AreEqual(96.0, fromAbove, 1e-2);
            // looking up at (5, 0): the closest point of the helix is the start point at z = 0
            double fromBelow = (helix as IGeoObject).Position(new GeoPoint(5, 0, -100), GeoVector.ZAxis, 1e-3);
            Assert.AreEqual(100.0, fromBelow, 1e-2);
        }

        [TestMethod]
        public void HelixBehindSolid_IsBehindTheTopFace()
        {
            Solid box = Make3D.MakeBox(new GeoPoint(-10, -10, 0), 20 * GeoVector.XAxis, 20 * GeoVector.YAxis, 20 * GeoVector.ZAxis);
            Face top = box.Shells[0].Faces.Single(f => f.Surface is PlaneSurface ps && Math.Abs(ps.Location.z - 20) < 1e-9);
            HelicalCurve helix = Helix(-60.0);
            GeoPoint eye = new GeoPoint(5, 0, 100);
            double faceDepth = (top as IGeoObject).Position(eye, -GeoVector.ZAxis, 1e-3);
            double helixDepth = (helix as IGeoObject).Position(eye, -GeoVector.ZAxis, 1e-3);
            Assert.AreEqual(80.0, faceDepth, 1e-6, "the top face at z = 20");
            Assert.AreEqual(156.0, helixDepth, 1e-2, "the top end of the helix at z = -56");
            Assert.IsTrue(helixDepth > faceDepth, "the helix hidden behind the box lies behind its top face");
        }
    }
}
