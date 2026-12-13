using CADability.GeoObject;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CADability.Tests
{
    /// <summary>
    /// Tests for <see cref="Shell.FeatureFromLoops"/>: whether a feature is a gap (hole) or a boss, and the orientation of the
    /// connection faces (oriented like the feature faces, reversed they close the rest of the shell).
    /// </summary>
    [TestClass]
    public class FeatureFromLoopsTests
    {
        private static Solid Box() => Make3D.MakeBox(GeoPoint.Origin, 20 * GeoVector.XAxis, 10 * GeoVector.YAxis, 10 * GeoVector.ZAxis);

        private static bool FindFeature(Solid solid, Func<Ellipse, bool> selectEdge, out IEnumerable<Face> featureFaces, out List<Face> connection, out bool isGap)
        {
            Shell shell = solid.Shells[0];
            List<Edge> loopEdges = shell.Edges.Where(e => e.Curve3D is Ellipse elli && selectEdge(elli)).ToList();
            Assert.IsTrue(loopEdges.Count > 0, "no loop edges found");
            return shell.FeatureFromLoops(loopEdges, out featureFaces, out connection, out isGap);
        }

        /// <summary>
        /// The normal of the planar connection face at height <paramref name="z"/>.
        /// </summary>
        private static GeoVector CapNormal(List<Face> connection, double z)
        {
            Face cap = connection.Single(f => f.Surface is PlaneSurface ps && Math.Abs(ps.Location.z - z) < 1e-6);
            return cap.Surface.GetNormal(cap.Area.GetSomeInnerPoint());
        }

        [TestMethod]
        public void CylindricalBoss_IsNoGap()
        {
            Solid solid = Solid.Unite(Box(), Make3D.MakeCylinder(new GeoPoint(5, 5, 10), GeoVector.XAxis, 3 * GeoVector.ZAxis));
            Assert.IsNotNull(solid);
            Assert.IsTrue(FindFeature(solid, elli => Math.Abs(elli.Center.z - 10) < 1e-6, out IEnumerable<Face> featureFaces, out List<Face> connection, out bool isGap));
            Assert.IsFalse(isGap);
            Assert.IsTrue(featureFaces.All(f => f.GetExtent(0.0).Zmin > 10 - 1e-6), "the feature faces are the boss");
            // like the outward oriented boss faces, the cap at its bottom points down
            Assert.IsTrue(CapNormal(connection, 10).z < 0);
        }

        [TestMethod]
        public void ThroughHole_IsGap()
        {
            Solid[] solids = Solid.Subtract(Box(), Make3D.MakeCylinder(new GeoPoint(5, 5, -1), GeoVector.XAxis, 12 * GeoVector.ZAxis));
            Assert.AreEqual(1, solids.Length);
            Assert.IsTrue(FindFeature(solids[0], elli => true, out IEnumerable<Face> featureFaces, out List<Face> connection, out bool isGap));
            Assert.IsTrue(isGap);
            Assert.IsTrue(featureFaces.All(f => f.Surface is ICylinder), "the feature faces are the wall of the hole");
            // like the wall of the hole, which points into the hole, the caps point into the hole volume
            Assert.IsTrue(CapNormal(connection, 10).z < 0);
            Assert.IsTrue(CapNormal(connection, 0).z > 0);
        }

        [TestMethod]
        public void BlindHole_IsGap()
        {
            Solid[] solids = Solid.Subtract(Box(), Make3D.MakeCylinder(new GeoPoint(5, 5, 5), GeoVector.XAxis, 6 * GeoVector.ZAxis));
            Assert.AreEqual(1, solids.Length);
            Assert.IsTrue(FindFeature(solids[0], elli => Math.Abs(elli.Center.z - 10) < 1e-6, out IEnumerable<Face> featureFaces, out List<Face> connection, out bool isGap));
            Assert.IsTrue(isGap);
            Assert.IsTrue(featureFaces.All(f => f.GetExtent(0.0).Zmin > 5 - 1e-6), "the feature faces are wall and bottom of the hole");
            Assert.IsTrue(CapNormal(connection, 10).z < 0);
        }

        [TestMethod]
        public void BoxBoss_IsNoGap()
        {   // a non-rotational boss
            Solid solid = Solid.Unite(Box(), Make3D.MakeBox(new GeoPoint(2, 2, 10), 4 * GeoVector.XAxis, 3 * GeoVector.YAxis, 2 * GeoVector.ZAxis));
            Assert.IsNotNull(solid);
            Shell shell = solid.Shells[0];
            // the edges where the boss stands on the box: lines at z=10 inside the top face of the box
            List<Edge> loopEdges = shell.Edges.Where(e => e.Curve3D is Line l && Math.Abs(l.StartPoint.z - 10) < 1e-6 && Math.Abs(l.EndPoint.z - 10) < 1e-6
                && l.StartPoint.x > 1 && l.StartPoint.x < 7 && l.EndPoint.x > 1 && l.EndPoint.x < 7 && l.StartPoint.y > 1 && l.EndPoint.y > 1).ToList();
            Assert.AreEqual(4, loopEdges.Count);
            Assert.IsTrue(shell.FeatureFromLoops(loopEdges, out IEnumerable<Face> featureFaces, out List<Face> connection, out bool isGap));
            Assert.IsFalse(isGap);
            Assert.IsTrue(CapNormal(connection, 10).z < 0);
        }
    }
}
