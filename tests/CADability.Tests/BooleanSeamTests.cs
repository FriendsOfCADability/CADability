using CADability.Curve2D;
using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// After a boolean operation that takes two faces as coincident, although their surfaces are up to the precision of the
    /// operation apart, the edges between the remaining faces must lie on the surfaces of both of their faces. The edges
    /// taken over from the other shell used to stay where they were, off the surface of the face they bound now: the meshes of
    /// neighbouring faces did not meet, and the volume of the result depended on the point the tetrahedra are spanned from.
    /// </summary>
    [TestClass]
    public class BooleanSeamTests
    {
        private static Solid Box(double x, double y, double z, double dx, double dy, double dz)
            => Make3D.MakeBox(new GeoPoint(x, y, z), dx * GeoVector.XAxis, dy * GeoVector.YAxis, dz * GeoVector.ZAxis);

        private static double Distance(ISurface surface, GeoPoint p) => surface.PointAt(surface.PositionOf(p)) | p;

        /// <summary>
        /// The greatest distance of a vertex or of a point of a 3d curve of an edge from the surfaces of the faces of the edge,
        /// and of the ends of the 2d curves of the edge from its vertices.
        /// </summary>
        private static double SeamDeviation(Shell shell)
        {
            double res = 0.0;
            foreach (Edge edge in shell.Edges)
            {
                if (edge.Curve3D == null) continue;
                foreach (Face face in new[] { edge.PrimaryFace, edge.SecondaryFace })
                {
                    if (face == null) continue;
                    for (int i = 0; i <= 4; i++) res = Math.Max(res, Distance(face.Surface, edge.Curve3D.PointAt(i / 4.0)));
                    res = Math.Max(res, Distance(face.Surface, edge.Vertex1.Position));
                    res = Math.Max(res, Distance(face.Surface, edge.Vertex2.Position));
                    if (edge.PrimaryFace == edge.SecondaryFace) continue; // a seam has two 2d curves on its face
                    ICurve2D c2d = edge.Curve2D(face);
                    GeoPoint start = face.Surface.PointAt(c2d.StartPoint), end = face.Surface.PointAt(c2d.EndPoint);
                    res = Math.Max(res, Math.Min(start | edge.Vertex1.Position, start | edge.Vertex2.Position));
                    res = Math.Max(res, Math.Min(end | edge.Vertex1.Position, end | edge.Vertex2.Position));
                }
            }
            return res;
        }

        /// <summary>The difference between the greatest and the smallest volume of the shell, with the tetrahedra spanned from different points.</summary>
        private static double VolumeSpread(Shell shell, double precision)
        {
            BoundingBox ext = shell.GetExtent(0.0);
            GeoPoint c = ext.GetCenter();
            double s = ext.Size;
            double min = double.MaxValue, max = double.MinValue;
            foreach (GeoPoint reference in new[] { GeoPoint.Origin, c, c + s * GeoVector.XAxis, c - s * GeoVector.YAxis, c + s * GeoVector.ZAxis, c + s * new GeoVector(1, 2, -3) })
            {
                double v = Shell.SignedVolume(shell.Faces, precision, reference);
                min = Math.Min(min, v);
                max = Math.Max(max, v);
            }
            return max - min;
        }

        private static Shell SingleShell(Solid[] result)
        {
            Assert.IsNotNull(result);
            Assert.AreEqual(1, result.Length, "number of solids");
            Assert.AreEqual(1, result[0].Shells.Length, "number of shells");
            Shell shell = result[0].Shells[0];
            Assert.AreEqual(0, shell.OpenEdges.Length, "open edges");
            foreach (Face face in shell.Faces) Assert.IsTrue(face.CheckConsistency(), "inconsistent face");
            return shell;
        }

        /// <summary>
        /// A box beside a face of a long bar, within the precision of the operation (1.2e-4): the pocket it cuts into the bar
        /// kept the vertices of the box at x == gap, while the face of the bar lies at x == 0. The volume of the result was
        /// 9576000.008 from the origin and 9575999.16 from a point beside the bar.
        /// </summary>
        [TestMethod]
        [DataRow(1e-5)]
        [DataRow(-1e-5)]
        [DataRow(1e-6)]
        [DataRow(-3e-7)]
        public void the_pocket_of_a_box_beside_a_face_of_a_long_bar_lies_in_that_face(double gap)
        {
            Solid bar = Box(0, 0, 0, 40, 3000, 80);
            Solid box = Box(gap, -50, 10, 20 - gap, 80, 40);
            Shell shell = SingleShell(Solid.Subtract(bar, box));
            Assert.AreEqual(0.0, SeamDeviation(shell), 1e-9, "edges off their faces");
            Assert.AreEqual(0.0, VolumeSpread(shell, 1e-3), 1e-3, "the volume depends on the reference point");
            Assert.AreEqual(40 * 3000 * 80 - 20 * 30 * 40, shell.Volume(1e-3), 1e-5, "volume");
        }

        /// <summary>
        /// A box on a cube, the precision of the operation (1e-5) above or below its top face: the walls of the box in the
        /// union must end in the top face of the cube.
        /// </summary>
        [TestMethod]
        [DataRow(1e-5, false)]
        [DataRow(-1e-5, false)]
        [DataRow(1e-6, true)]
        [DataRow(-1e-6, true)]
        public void a_box_united_with_a_cube_stands_on_its_face(double gap, bool overAnEdge)
        {
            Solid cube = Box(0, 0, 0, 10, 10, 10);
            Solid box = overAnEdge ? Box(5, 2, 10 + gap, 10, 6, 5) : Box(2, 2, 10 + gap, 6, 6, 5);
            Solid union = Solid.Unite(cube, box);
            Assert.IsNotNull(union);
            Shell shell = SingleShell(new[] { union });
            Assert.AreEqual(0.0, SeamDeviation(shell), 1e-9, "edges off their faces");
            Assert.AreEqual(0.0, VolumeSpread(shell, 1e-3), 1e-9, "the volume depends on the reference point");
        }

        /// <summary>
        /// A cylinder standing on a cube, the precision of the operation above or below its top face: the circle where it meets
        /// the cube must lie in the top face, not in the bottom of the cylinder.
        /// </summary>
        [TestMethod]
        [DataRow(1e-5)]
        [DataRow(-1e-5)]
        public void a_cylinder_united_with_a_cube_stands_on_its_face(double gap)
        {
            Solid cube = Box(0, 0, 0, 10, 10, 10);
            Solid cylinder = Make3D.MakeCylinder(new GeoPoint(5, 5, 10 + gap), 3 * GeoVector.XAxis, 5 * GeoVector.ZAxis);
            Solid union = Solid.Unite(cube, cylinder);
            Assert.IsNotNull(union);
            Shell shell = SingleShell(new[] { union });
            Assert.AreEqual(0.0, SeamDeviation(shell), 1e-9, "edges off their faces");
            Assert.AreEqual(1000 + 9 * Math.PI * 5, shell.Volume(1e-4), 1e-3, "volume");
        }
    }
}
