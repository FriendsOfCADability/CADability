using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// Rounding all twelve edges of a box makes a spherical patch at each of the eight corners: the octant of a box
    /// minus a sphere centred on the corner (RoundEdges.createExtensionThreeEdges, BooleanOperation). After the merge of
    /// the ShapeIt kernel two of the eight patches were missing (volume pi/3 too big): the patch was cut with master's
    /// Make3D.MakeSphere, whose poles lie on the cutting planes, instead of ShapeIt's sphere without poles, and
    /// SphericalSurface.CircleIntersection split the arcs on the faces of that sphere half a period away from their bounds.
    /// </summary>
    [TestClass]
    public class RoundAllEdgesOfABoxTests
    {
        [TestMethod]
        public void rounding_all_edges_of_a_box_gives_eight_corner_patches()
        {
            Solid box = Make3D.MakeBox(GeoPoint.Origin, 10 * GeoVector.XAxis, 10 * GeoVector.YAxis, 10 * GeoVector.ZAxis);
            Shell shell = box.Shells[0];
            Shell? rounded = shell.RoundEdges(shell.Edges, 1.0);
            Assert.IsNotNull(rounded);
            Assert.AreEqual(0, rounded.OpenEdges.Length, "open edges");
            // a corner patch may consist of more than one face, but each corner has one
            int corners = rounded.Faces.Where(f => f.Surface is SphericalSurface).Select(f => ((SphericalSurface)f.Surface).Location)
                .Aggregate(new List<GeoPoint>(), (l, p) => { if (!l.Exists(q => (q | p) < 1e-6)) l.Add(p); return l; }).Count;
            Assert.AreEqual(8, corners, "spherical corner patches");
            // the box minus a quarter cylinder (1 - pi/4) of length 8 along each edge and a sphere octant cut (1 - pi/6) at each corner
            double expected = 1000 - 12 * (1 - Math.PI / 4) * 8 - 8 * (1 - Math.PI / 6);
            Assert.AreEqual(expected, Solid.MakeSolid(rounded).Volume(1e-4), 1e-5 * expected);
        }

        /// <summary>
        /// The patch itself: each of the eight octants around the centre of a sphere without poles
        /// (<see cref="Face.MakeNonPolarSphere(GeoPoint, GeoVector)"/>), minus that sphere.
        /// </summary>
        [TestMethod]
        public void an_octant_minus_a_sphere_without_poles_on_its_corner()
        {
            GeoPoint c = new GeoPoint(1, 9, 1);
            double expected = 8 - Math.PI / 6;
            for (int sx = -1; sx <= 1; sx += 2) for (int sy = -1; sy <= 1; sy += 2) for (int sz = -1; sz <= 1; sz += 2)
            {
                GeoPoint corner = new GeoPoint(c.x + Math.Min(0, sx) * 2, c.y + Math.Min(0, sy) * 2, c.z + Math.Min(0, sz) * 2);
                Solid octant = Make3D.MakeBox(corner, 2 * GeoVector.XAxis, 2 * GeoVector.YAxis, 2 * GeoVector.ZAxis);
                Shell[] sphere = Make3D.SewFaces(Face.MakeNonPolarSphere(c, GeoVector.ZAxis));
                Assert.AreEqual(1, sphere.Length);
                Solid[] res = BooleanOperation.Subtract(octant, Solid.MakeSolid(sphere[0]));
                Assert.AreEqual(1, res.Length, $"octant {sx} {sy} {sz}");
                Assert.AreEqual(expected, res[0].Volume(1e-4), 1e-6 * expected, $"octant {sx} {sy} {sz}");
            }
        }
    }
}
