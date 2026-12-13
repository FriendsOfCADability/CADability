using CADability.GeoObject;
using System.Runtime.CompilerServices;
using IOPath = System.IO.Path;

namespace CADability.Tests
{
    /// <summary>
    /// Creation of single faces in the STEP import (Face.MakeFacesFromStepAdvancedFace).
    /// </summary>
    [TestClass]
    public class StepFaceTests
    {
        private static string StepFile(string name, [CallerFilePath] string thisFile = "")
            => IOPath.Combine(IOPath.GetDirectoryName(thisFile)!, "Files", "Step", name);

        private static IEnumerable<Face> Faces(GeoObjectList list)
        {
            foreach (IGeoObject go in list)
            {
                if (go is Face f) yield return f;
                else if (go is Shell s) foreach (Face sf in s.Faces) yield return sf;
                else if (go is Solid so) foreach (Shell sh in so.Shells) foreach (Face sf in sh.Faces) yield return sf;
                else if (go is Block b) foreach (Face bf in Faces(b.Children)) yield return bf;
            }
        }

        /// <summary>
        /// A spherical octant (the corner of a rounded box, tilted by 35 degrees) bounded by three quarter circles.
        /// The orientation of the sphere, which keeps the poles away from the outline, put the seam exactly through
        /// one corner. The face was then split at the seam, the circles were cut 6.5e-4 away from the corner and a
        /// 0.0013 long seam edge without a neighbour remained, which made CombineConnectedFaces fail for the whole shell.
        /// The seam must be rotated away from the vertices, as it is done for cylinders, cones and tori.
        /// </summary>
        [TestMethod]
        public void a_sphere_seam_through_a_corner_does_not_split_the_face()
        {
            ImportStep import = new ImportStep();
            GeoObjectList imported = import.Read(StepFile("sphere_octant_seam_vertex.stp"));
            Face face = Faces(imported).Single();
            Assert.IsInstanceOfType(face.Surface, typeof(SphericalSurface));
            Assert.AreEqual(3, face.AllEdges.Length, "the three quarter circles, no additional seam edge");
            Assert.IsTrue(face.CheckConsistency(), "consistent face");
            foreach (Edge edge in face.AllEdges)
            {
                Assert.IsNotNull(edge.Curve2D(face), "2d curve of each edge");
                Assert.IsTrue(edge.Curve3D.Length > 1.0, "the circles are not cut at the seam");
            }
        }

        /// <summary>
        /// A sphere made of two hemispheres, which are bounded by a great circle through the poles of the spherical surface
        /// (two half circles between the poles), like a sphere from Rhino. The import rotates the sphere to keep the poles
        /// away from the outline, so each hemisphere has a single open loop which runs once around the period and must be
        /// closed by one of the poles. Two errors made this fail:
        /// the pole was chosen by the area from the pole point, which has a meaningless sign when the loop is not parallel
        /// to the pole line, so one hemisphere was not imported; and the rotated sphere was always oriented inward, because
        /// its axes were left-handed, which is not repaired for faces with an open loop.
        /// </summary>
        [TestMethod]
        public void a_sphere_from_two_hemispheres_is_closed_and_oriented_outward()
        {
            ImportStep import = new ImportStep();
            GeoObjectList imported = import.Read(StepFile("sphere_two_hemispheres.stp"));
            Assert.AreEqual(0, import.Problems.Count, "import problems: " + string.Join("; ", import.Problems.Select(p => $"#{p.Key} {p.Value}")));
            Solid solid = imported.OfType<Solid>().Single();
            Assert.AreEqual(0, solid.Shells[0].OpenEdgesExceptPoles.Length, "closed");
            Assert.AreEqual(4.0 / 3.0 * Math.PI * 1000.0, solid.Volume(1e-3), 4.0, "the volume of the sphere, positive for outward normals");
            foreach (Face face in solid.Shells[0].Faces)
            {
                Assert.IsInstanceOfType(face.Surface, typeof(SphericalSurface));
                GeoPoint2D uv = face.Area.GetExtent().GetCenter();
                GeoPoint p = face.Surface.PointAt(uv);
                Assert.AreEqual(1.0, face.Surface.GetNormal(uv).Normalized * (p - GeoPoint.Origin).Normalized, 1e-6, "the normal points outward");
            }
        }

        /// <summary>
        /// A pin (radius 0.4, the circle in the plane z = 0 around (0, 10, 0), extruded 4.5 along the slightly inclined
        /// direction (0.02, 0, 1)) whose mantle is a SURFACE_OF_LINEAR_EXTRUSION of the circle with a seam edge, closed by
        /// two planar discs. The file is written by hand for this test; the case was found with a wire of the battery holder
        /// in the FreeCAD library. The periodic face is split
        /// into two halves; the 2d curve of a reversed half circle ending at the seam was moved by a whole period, because
        /// reversing its 3d curve (which the ProjectedCurve shares) left the anchor of the ProjectedCurve at the point of the
        /// other end. The moves to bring it into the period then jumped by two periods and the face was not imported.
        /// </summary>
        [TestMethod]
        public void an_extrusion_of_a_circle_with_a_seam_is_imported_as_closed_solid()
        {
            ImportStep import = new ImportStep();
            GeoObjectList imported = import.Read(StepFile("extrusion_pin_seam.stp"));
            Assert.AreEqual(0, import.Problems.Count, "import problems: " + string.Join("; ", import.Problems.Select(p => $"#{p.Key} {p.Value}")));
            Solid solid = imported.OfType<Solid>().Single();
            Assert.AreEqual(0, solid.Shells[0].OpenEdgesExceptPoles.Length, "closed");
            Assert.AreEqual(Math.PI * 0.4 * 0.4 * 4.5 / Math.Sqrt(1.0004), solid.Volume(1e-4), 1e-3, "the volume of the oblique cylinder");
        }

        /// <summary>
        /// A cylindrical band whose lower bound runs up to a vertex 0.008 off the cylinder, within the uncertainty of 0.05 of
        /// the file, as tool models from Walter do (issue #593). No curve on the surface can reach such a vertex: the 2d curves end
        /// at the point of the cylinder closest to the vertex, and so does the seam line made where the face is split, which
        /// meets a B-spline edge where it is 0.004 off the cylinder. Face.CheckConsistency demanded 1e-4 at the vertex itself and
        /// reported each such face as "inconsistent face", although it was imported.
        /// </summary>
        [TestMethod]
        public void a_vertex_off_the_surface_within_the_uncertainty_makes_a_consistent_face()
        {
            ImportStep import = new ImportStep();
            GeoObjectList imported = import.Read(StepFile("cylinder_vertex_off_surface.stp"));
            Assert.AreEqual(0, import.Problems.Count, "import problems: " + string.Join("; ", import.Problems.Select(p => $"#{p.Key} {p.Value}")));
            List<Face> faces = Faces(imported).ToList();
            Assert.IsTrue(faces.Count > 0, "the face is imported");
            double area = 0.0;
            foreach (Face face in faces)
            {
                Assert.IsInstanceOfType(face.Surface, typeof(CylindricalSurface));
                Assert.IsTrue(face.CheckConsistency(), "consistent face");
                face.GetTriangulation(0.01, out GeoPoint[] points, out _, out int[] indices, out _);
                for (int i = 0; i < indices.Length; i += 3)
                {
                    area += ((points[indices[i + 1]] - points[indices[i]]) ^ (points[indices[i + 2]] - points[indices[i]])).Length / 2.0;
                }
            }
            // the band of radius 5 and height 10 without the triangle (in u and z) below the two B-spline edges, which rise
            // to a height of 3 over half the circumference
            double expected = 2.0 * Math.PI * 5.0 * 10.0 - 5.0 * Math.PI * 3.0 / 2.0;
            Assert.AreEqual(expected, area, 0.5, "the area of the band");
        }

        /// <summary>
        /// A closed shell made of a single face, whose surface is closed in both directions and whose only bound is a vertex
        /// loop, like the cutting rings in the simulation model of a Walter porcupine cutter (issue #593): a surface of
        /// revolution of an ellipse, and a torus. The vertex loops were removed as poles, and a face without bounds was not
        /// imported. The face covers the whole surface.
        /// </summary>
        [TestMethod]
        [DataRow("revolved_ellipse_vertex_loop.stp", 2.0 * Math.PI * 20.0 * Math.PI * 4.0 * 2.0, DisplayName = "surface of revolution")]
        [DataRow("torus_vertex_loop.stp", 2.0 * Math.PI * 20.0 * Math.PI * 3.0 * 3.0, DisplayName = "torus")]
        public void a_closed_surface_bounded_by_a_vertex_loop_makes_a_closed_solid(string file, double volume)
        {
            ImportStep import = new ImportStep();
            GeoObjectList imported = import.Read(StepFile(file));
            Assert.AreEqual(0, import.Problems.Count, "import problems: " + string.Join("; ", import.Problems.Select(p => $"#{p.Key} {p.Value}")));
            Solid solid = imported.OfType<Solid>().Single();
            Assert.AreEqual(0, solid.Shells[0].OpenEdges.Length, "closed");
            Assert.AreEqual(volume, solid.Volume(1e-3), volume * 1e-3, "the volume (Pappus), positive for outward normals");
            foreach (Face face in solid.Shells[0].Faces)
            {
                Assert.IsTrue(face.CheckConsistency(), "consistent face");
                GeoPoint2D uv = face.Area.GetExtent().GetCenter();
                GeoPoint p = face.Surface.PointAt(uv);
                GeoPoint onCenterCircle = GeoPoint.Origin + 20.0 * new GeoVector(p.x, p.y, 0.0).Normalized; // the centre line of the ring
                Assert.IsTrue(face.Surface.GetNormal(uv) * (p - onCenterCircle) > 0.0, "the normal points outward");
            }
        }
    }
}
