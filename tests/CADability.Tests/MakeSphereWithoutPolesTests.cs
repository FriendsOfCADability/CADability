using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// <see cref="Make3D.MakeSphereWithoutPoles(GeoPoint, double)"/>: the same sphere as <see cref="Make3D.MakeSphere"/>, but without
    /// edges or vertices at the poles of its surfaces.
    /// </summary>
    [TestClass]
    public class MakeSphereWithoutPolesTests
    {
        [TestMethod]
        public void the_sphere_has_the_volume_of_a_sphere_and_no_pole_edges()
        {
            const double r = 4.0;
            Solid sphere = Make3D.MakeSphereWithoutPoles(new GeoPoint(1, 2, 3), r);
            Assert.IsNotNull(sphere);
            Shell shell = sphere.Shells[0];
            Assert.AreEqual(0, shell.OpenEdgesExceptPoles.Length);
            foreach (Edge edge in shell.Edges)
            {
                Assert.IsNotNull(edge.Curve3D, "no pole edge (an edge without a 3d curve)");
                Assert.AreNotSame(edge.Vertex1, edge.Vertex2, "no closed edge");
            }
            Assert.AreEqual(4.0 / 3.0 * Math.PI * r * r * r, sphere.Volume(1e-4), 1e-3);
            BoundingCube ext = sphere.GetExtent(0.0);
            Assert.AreEqual(1 - r, ext.Xmin, 1e-6);
            Assert.AreEqual(3 + r, ext.Zmax, 1e-6);
        }

        [TestMethod]
        public void a_box_minus_the_sphere_without_poles_has_the_same_volume_as_with_the_other_sphere()
        {
            Solid box = Make3D.MakeBox(GeoPoint.Origin, 10 * GeoVector.XAxis, 10 * GeoVector.YAxis, 10 * GeoVector.ZAxis);
            Solid[] withPoles = Solid.Subtract(box, Make3D.MakeSphere(new GeoPoint(10, 10, 10), 4));
            Solid[] withoutPoles = Solid.Subtract(box, Make3D.MakeSphereWithoutPoles(new GeoPoint(10, 10, 10), 4));
            double expected = 1000 - Math.PI * 64 / 6; // an eighth of the sphere is cut away
            Assert.AreEqual(expected, withPoles.Sum(s => s.Volume(1e-4)), 1e-2);
            Assert.AreEqual(expected, withoutPoles.Sum(s => s.Volume(1e-4)), 1e-2);
        }

        [TestMethod]
        public void the_intersection_of_a_line_parallel_to_a_plane_throws()
        {   // the behaviour of CADability 1.9: ShapeIt returns GeoPoint.Invalid, the merged kernel keeps throwing
            Assert.ThrowsException<PlaneException>(() => Plane.XYPlane.Intersect(new GeoPoint(0, 0, 1), GeoVector.XAxis));
            Assert.IsFalse(Plane.XYPlane.Intersect(new GeoPoint(0, 0, 1), GeoVector.XAxis, out GeoPoint _));
            Assert.AreEqual(new GeoPoint(1, 2, 0), Plane.XYPlane.Intersect(new GeoPoint(1, 2, 5), -GeoVector.ZAxis));
        }
    }
}
