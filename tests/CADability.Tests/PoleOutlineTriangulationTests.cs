using System;
using System.Linq;
using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// The triangulation of faces with a pole (an edge without a 3d curve): the two halves of <see cref="Make3D.MakeSphere"/>
    /// and a cone with its apex. The outline of such a face had only one point on the pole, so the first triangles were
    /// strips from one meridian to the other and the refinement needed 2.5 times as many triangles as it does with a few
    /// points on the 2d curve of the pole. That made everything that triangulates a sphere slow: <see cref="Shell.Volume"/>,
    /// the display and <see cref="ShellExtensions.MakeHollow"/>, whose boolean operations compute volumes (most of the time
    /// of hollowing out a sphere was spent there).
    /// </summary>
    [TestClass]
    public class PoleOutlineTriangulationTests
    {
        private const double radius = 20.0;

        private static int Triangles(Shell shell, double precision)
        {
            int triangles = 0;
            foreach (Face face in shell.Faces)
            {
                face.GetTriangulation(precision, out GeoPoint[] _, out GeoPoint2D[] _, out int[] triangleIndex, out BoundingBox _);
                triangles += triangleIndex.Length / 3;
            }
            return triangles;
        }

        /// <summary>
        /// The number of triangles of the sphere with poles (radius 20) at the given precision: 7784 and 48684 before the
        /// pole got more than one point in the outline, 3460 and 19216 after. All points of the mesh are on the sphere, and
        /// the triangles are as close to it as before (inside a face up to five times the precision, see
        /// <see cref="Face.GetTriangulation"/>), so the volume is as precise as the precision allows.
        /// </summary>
        [TestMethod]
        [DataRow(0.03, 5000, 5e-5)]
        [DataRow(0.007, 30000, 5e-6)]
        public void a_sphere_with_poles_needs_no_more_triangles_than_its_precision_asks_for(double precision, int maxTriangles, double volumeTolerance)
        {
            Shell sphere = Make3D.MakeSphere(GeoPoint.Origin, radius).Shells[0];
            Assert.IsTrue(sphere.Edges.Any(e => e.Curve3D == null), "the sphere has no poles");
            int triangles = Triangles(sphere, precision);
            Assert.IsTrue(triangles <= maxTriangles, $"{triangles} triangles at the precision {precision}, expected at most {maxTriangles}");
            double maxDeviation = 0.0;
            foreach (Face face in sphere.Faces)
            {
                face.GetTriangulation(precision, out GeoPoint[] points, out GeoPoint2D[] _, out int[] index, out BoundingBox _);
                foreach (GeoPoint p in points) Assert.AreEqual(radius, p | GeoPoint.Origin, 1e-9, "a point of the mesh is not on the sphere");
                for (int i = 0; i < index.Length; i += 3)
                {
                    GeoPoint centre = new GeoPoint(points[index[i]], points[index[i + 1]], points[index[i + 2]]);
                    maxDeviation = Math.Max(maxDeviation, radius - (centre | GeoPoint.Origin));
                }
            }
            Assert.IsTrue(maxDeviation <= 5.0 * precision, $"a triangle is {maxDeviation} away from the sphere at the precision {precision}");
            double exact = 4.0 / 3.0 * Math.PI * radius * radius * radius;
            Assert.AreEqual(exact, sphere.Volume(precision), exact * volumeTolerance);
        }

        /// <summary>
        /// The same for a cone with its apex (radius 10, height 20): 732 and 4328 triangles before, 370 and 1798 after.
        /// </summary>
        [TestMethod]
        [DataRow(0.03, 550, 1e-4)]
        [DataRow(0.007, 3000, 1e-5)]
        public void a_cone_with_an_apex_needs_no_more_triangles_than_its_precision_asks_for(double precision, int maxTriangles, double volumeTolerance)
        {
            Shell cone = Make3D.MakeCone(GeoPoint.Origin, GeoVector.XAxis, 20 * GeoVector.ZAxis, 10, 0).Shells[0];
            Assert.IsTrue(cone.Edges.Any(e => e.Curve3D == null), "the cone has no apex edge");
            int triangles = Triangles(cone, precision);
            Assert.IsTrue(triangles <= maxTriangles, $"{triangles} triangles at the precision {precision}, expected at most {maxTriangles}");
            double exact = Math.PI * 100.0 * 20.0 / 3.0;
            Assert.AreEqual(exact, cone.Volume(precision), exact * volumeTolerance);
        }

        /// <summary>
        /// Hollowing out a sphere (radius 20, wall 2) without openings gives the sphere with a spherical cavity of radius 18,
        /// for the sphere with poles and for the one without. The time is not checked here (a bound would not be stable on a
        /// loaded machine); measured in a Release build, the sphere with poles took 220 ms of CPU time before the poles got
        /// their points and 110 ms after, the one without poles 80 to 90 ms.
        /// </summary>
        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void hollowing_out_a_sphere_gives_a_spherical_cavity(bool withPoles)
        {
            Solid solid = withPoles ? Make3D.MakeSphere(GeoPoint.Origin, radius) : Make3D.MakeSphereWithoutPoles(GeoPoint.Origin, radius);
            Shell[] hollow = solid.Shells[0].MakeHollow(Array.Empty<Face>(), 2.0);
            Assert.AreEqual(1, hollow.Length);
            Assert.AreEqual(0, hollow[0].OpenEdgesExceptPoles.Length, "the hollow sphere has open edges");
            Assert.AreEqual(4, hollow[0].Faces.Length, "two faces of the sphere and two of the cavity");
            Assert.AreEqual(2, hollow[0].GetConnectedFaceSets().Count, "the hull and the cavity");
            foreach (Face face in hollow[0].Faces)
            {
                SphericalSurface surface = face.Surface as SphericalSurface;
                Assert.IsNotNull(surface, "a face of the hollow sphere is not spherical");
                Assert.IsTrue(Math.Abs(surface.RadiusX - radius) < 1e-9 || Math.Abs(surface.RadiusX - (radius - 2.0)) < 1e-9, $"a sphere of radius {surface.RadiusX}");
            }
            double exact = 4.0 / 3.0 * Math.PI * (radius * radius * radius - 18.0 * 18.0 * 18.0);
            Assert.AreEqual(exact, hollow[0].Volume(0.01), exact * 2e-5);
        }
    }
}
