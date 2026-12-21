using CADability.Attribute;
using CADability.GeoObject;
using CADability.Shapes;

namespace CADability.Tests
{
    /// <summary>
    /// <see cref="Make3D.SewFaces"/> with a face all the way around a periodic surface, as
    /// <see cref="Face.MakeFace(ISurface, BoundingRect)"/> makes it (two closed circles and two edges on the same line where
    /// it meets itself), and with edges that meet two edges of the other face: the full circle of the cylinder against the
    /// two arcs of a disc of <see cref="Border.MakeCircle"/>.
    /// <para>
    /// The closed circle starts and ends in one vertex, and the sewing took every open edge at that vertex for an edge
    /// "between the same two vertices": an arc of the disc which starts there replaced the full circle and got the vertex
    /// at its far end merged into the one at its start. The shell was not consistent, the other arc stayed open, and
    /// <see cref="Solid.Subtract"/> threw an <c>EllipseException</c> where it tried to move the end of that arc onto its
    /// start. With the disc turned, nothing was connected at all. The two edges where the face meets itself became a seam
    /// edge, the same face on both sides, which <see cref="Face.Area"/> does not support.
    /// </para>
    /// </summary>
    [TestClass]
    public class SewDiscTests
    {
        private static readonly GeoVector X = GeoVector.XAxis, Y = GeoVector.YAxis, Z = GeoVector.ZAxis;

        /// <summary>The disc which closes a surface of revolution around the z-axis at the parameter v, turned by <paramref name="rot"/>.</summary>
        private static Face Disc(ISurface surface, double v, double rot)
        {
            GeoPoint p = surface.PointAt(new GeoPoint2D(0, v));
            GeoVector dx = new GeoVector(Math.Cos(rot), Math.Sin(rot), 0), dy = new GeoVector(-Math.Sin(rot), Math.Cos(rot), 0);
            double radius = Math.Sqrt(p.x * p.x + p.y * p.y);
            return Face.MakeFace(new PlaneSurface(new Plane(new GeoPoint(0, 0, p.z), dx, dy)), new SimpleShape(Border.MakeCircle(GeoPoint2D.Origin, radius)));
        }

        private static Face[] CylinderWithDiscs(double rot)
        {
            ISurface cylinder = new CylindricalSurface(GeoPoint.Origin, 10 * X, 10 * Y, Z);
            return new Face[] { Face.MakeFace(cylinder, new BoundingRect(0, 0, 2 * Math.PI, 20)), Disc(cylinder, 0, rot), Disc(cylinder, 20, rot) };
        }

        private static double TriangulatedArea(Shell shell)
        {
            double area = 0.0;
            foreach (Face face in shell.Faces)
            {
                face.GetTriangulation(0.01, out GeoPoint[] points, out _, out int[] triangles, out _);
                for (int i = 0; i < triangles.Length; i += 3) area += ((points[triangles[i + 1]] - points[triangles[i]]) ^ (points[triangles[i + 2]] - points[triangles[i]])).Length / 2.0;
            }
            return area;
        }

        private static void AssertClosed(Shell shell, double volume, double area, string what)
        {
            Assert.AreEqual(0, shell.OpenEdgesExceptPoles.Length, what + ": open edges");
            foreach (Face face in shell.Faces)
            {
                Assert.IsTrue(face.CheckConsistency(), what + ": consistent face");
                foreach (Edge edge in face.AllEdges)
                {
                    Assert.AreNotSame(edge.PrimaryFace, edge.SecondaryFace, what + ": a seam edge, the same face on both sides");
                    if (edge.Curve3D == null) continue; // a pole
                    Assert.IsTrue((edge.Curve3D.StartPoint | edge.Vertex1.Position) < 1e-6, what + ": an edge starts in its vertex");
                    Assert.IsTrue((edge.Curve3D.EndPoint | edge.Vertex2.Position) < 1e-6, what + ": an edge ends in its vertex");
                }
            }
            Assert.IsTrue(shell.CheckConsistency(), what + ": consistent shell");
            Assert.AreEqual(volume, shell.Volume(0.001), volume * 1e-6, what + ": volume");
            Assert.AreEqual(area, TriangulatedArea(shell), area * 5e-3, what + ": area");
        }

        /// <summary>
        /// The reproduction. With the disc not turned, one end of its arcs is where the circles of the cylinder start;
        /// turned, both ends are somewhere on the circles.
        /// </summary>
        [TestMethod]
        [DataRow(0.0)]
        [DataRow(0.7)]
        [DataRow(Math.PI / 2)]
        [DataRow(Math.PI)]
        [DataRow(4.0)]
        public void a_face_around_a_cylinder_and_two_discs_make_a_closed_shell(double rot)
        {
            GeoObjectList sewn = Make3D.SewFacesAndShells(new GeoObjectList(CylinderWithDiscs(rot)));

            Assert.AreEqual(1, sewn.Count, "shells");
            Shell shell = (Shell)sewn[0];
            Assert.AreEqual(4, shell.Faces.Length, "faces: the cylinder in two halves and the discs");
            AssertClosed(shell, Math.PI * 100 * 20, 2 * Math.PI * 10 * 20 + 2 * Math.PI * 100, "sewn");
            Shell clone = (Shell)shell.Clone();
            AssertClosed(clone, Math.PI * 100 * 20, 2 * Math.PI * 10 * 20 + 2 * Math.PI * 100, "clone");
        }

        /// <summary><see cref="Solid.Subtract"/> threw an <c>EllipseException</c>; the other operations for comparison.</summary>
        [TestMethod]
        [DataRow(0.0)]
        [DataRow(0.7)]
        public void booleans_work_with_the_sewn_cylinder(double rot)
        {
            // the part of the box inside of the cylinder: -5 <= x <= sqrt(100 - y^2), -5 <= y <= 5, 5 high
            double common = 5 * (50 + 2 * (2.5 * Math.Sqrt(75) + 50 * Math.Asin(0.5)));
            double cylinder = Math.PI * 100 * 20, box = 30 * 10 * 5;
            Solid Sewn() => Solid.MakeSolid((Shell)Make3D.SewFacesAndShells(new GeoObjectList(CylinderWithDiscs(rot)))[0]);
            Solid Box() => Make3D.MakeBox(new GeoPoint(-5, -5, 5), 30 * X, 10 * Y, 5 * Z);

            Solid[] difference = Solid.Subtract(Sewn(), Box());
            Assert.AreEqual(1, difference.Length, "parts of the difference");
            Assert.AreEqual(cylinder - common, difference[0].Volume(0.001), 1e-3, "difference");

            Solid[] intersection = Solid.Intersect(Sewn(), Box());
            Assert.AreEqual(1, intersection.Length, "parts of the intersection");
            Assert.AreEqual(common, intersection[0].Volume(0.001), 1e-3, "intersection");

            Solid union = Solid.Unite(Sewn(), Box());
            Assert.IsNotNull(union, "union");
            Assert.AreEqual(cylinder + box - common, union.Volume(0.001), 1e-3, "union");
        }

        /// <summary>
        /// Two faces all the way around, one on top of the other and turned against it: the arcs of their halves overlap
        /// in part, each has a vertex of the other one on it.
        /// </summary>
        [TestMethod]
        [DataRow(1.0)]
        [DataRow(Math.PI / 2)]
        public void two_cylinders_turned_against_each_other(double rot)
        {
            GeoVector dx = new GeoVector(Math.Cos(rot), Math.Sin(rot), 0), dy = new GeoVector(-Math.Sin(rot), Math.Cos(rot), 0);
            ISurface lower = new CylindricalSurface(GeoPoint.Origin, 10 * X, 10 * Y, Z);
            ISurface upper = new CylindricalSurface(GeoPoint.Origin, 10 * dx, 10 * dy, Z);
            Face[] faces = new Face[]
            {
                Face.MakeFace(lower, new BoundingRect(0, 0, 2 * Math.PI, 8)), Face.MakeFace(upper, new BoundingRect(0, 8, 2 * Math.PI, 20)),
                Disc(lower, 0, 0.3), Disc(upper, 20, 0.3)
            };

            Shell[] shells = Make3D.SewFaces(faces);

            Assert.AreEqual(1, shells.Length, "shells");
            Assert.AreEqual(6, shells[0].Faces.Length, "faces");
            AssertClosed(shells[0], Math.PI * 100 * 20, 2 * Math.PI * 10 * 20 + 2 * Math.PI * 100, "two cylinders");
        }

        /// <summary>A cone between two discs, and the surfaces which are closed by themselves.</summary>
        [TestMethod]
        [DataRow("cone", 0.7)]
        [DataRow("cone", 0.0)]
        [DataRow("torus", 0.0)]
        [DataRow("sphere", 0.0)]
        public void other_surfaces_all_the_way_around(string name, double rot)
        {
            Face[] faces;
            double volume, area;
            int count;
            switch (name)
            {
                case "cone":
                    {
                        ISurface cone = new ConicalSurface(GeoPoint.Origin, X, Y, Z, Math.PI / 6);
                        Face bottom = Disc(cone, 5, rot), top = Disc(cone, 20, rot);
                        GeoPoint p1 = cone.PointAt(new GeoPoint2D(0, 5)), p2 = cone.PointAt(new GeoPoint2D(0, 20));
                        double r1 = Math.Abs(p1.x), r2 = Math.Abs(p2.x), h = Math.Abs(p2.z - p1.z);
                        faces = new Face[] { Face.MakeFace(cone, new BoundingRect(0, 5, 2 * Math.PI, 20)), bottom, top };
                        volume = Math.PI * h * (r1 * r1 + r1 * r2 + r2 * r2) / 3;
                        area = Math.PI * (r1 + r2) * Math.Sqrt(h * h + (r2 - r1) * (r2 - r1)) + Math.PI * (r1 * r1 + r2 * r2);
                        count = 4;
                    }
                    break;
                case "torus":
                    faces = new Face[] { Face.MakeFace(new ToroidalSurface(GeoPoint.Origin, X, Y, Z, 20, 5), new BoundingRect(0, 0, 2 * Math.PI, 2 * Math.PI)) };
                    volume = 2 * Math.PI * Math.PI * 20 * 25;
                    area = 4 * Math.PI * Math.PI * 20 * 5;
                    count = 4;
                    break;
                default:
                    faces = new Face[] { Face.MakeFace(new SphericalSurface(GeoPoint.Origin, 10 * X, 10 * Y, 10 * Z), new BoundingRect(0, -Math.PI / 2, 2 * Math.PI, Math.PI / 2)) };
                    volume = 4.0 / 3.0 * Math.PI * 1000;
                    area = 4 * Math.PI * 100;
                    count = 2;
                    break;
            }

            Shell[] shells = Make3D.SewFaces(faces);

            Assert.AreEqual(1, shells.Length, "shells");
            Assert.AreEqual(count, shells[0].Faces.Length, "faces");
            AssertClosed(shells[0], volume, area, name);
        }

        /// <summary>
        /// The halves of the face all the way around take its place in the shell with its attributes; the array of the
        /// caller and the faces which are not split stay what they were.
        /// </summary>
        [TestMethod]
        public void the_halves_have_the_attributes_of_the_face_and_other_faces_stay_the_same_objects()
        {
            Face[] faces = CylinderWithDiscs(0.7);
            Face around = faces[0], bottom = faces[1], top = faces[2];
            around.ColorDef = new ColorDef("around", System.Drawing.Color.FromArgb(10, 20, 30));
            bottom.ColorDef = new ColorDef("bottom", System.Drawing.Color.FromArgb(40, 50, 60));

            Shell shell = Make3D.SewFaces(faces)[0];

            Assert.AreSame(around, faces[0], "the array of the caller is not changed");
            CollectionAssert.Contains(shell.Faces, bottom, "the disc is the face that was given");
            CollectionAssert.Contains(shell.Faces, top, "the disc is the face that was given");
            CollectionAssert.DoesNotContain(shell.Faces, around, "the face all the way around is replaced by its halves");
            Face[] halves = shell.Faces.Where(face => face.Surface is CylindricalSurface).ToArray();
            Assert.AreEqual(2, halves.Length, "halves");
            foreach (Face half in halves) Assert.AreEqual("around", half.ColorDef?.Name, "colour of a half");
        }

        /// <summary>A face over a part of the period has no edges of its own to connect and is not split.</summary>
        [TestMethod]
        public void a_face_over_a_part_of_the_period_is_not_split()
        {
            ISurface cylinder = new CylindricalSurface(GeoPoint.Origin, 10 * X, 10 * Y, Z);
            Face first = Face.MakeFace(cylinder, new BoundingRect(0, 0, 1.5 * Math.PI, 20));
            Face second = Face.MakeFace(cylinder.Clone(), new BoundingRect(1.5 * Math.PI, 0, 2 * Math.PI, 20));

            Shell[] shells = Make3D.SewFaces(new Face[] { first, second });

            Assert.AreEqual(1, shells.Length, "shells");
            CollectionAssert.AreEquivalent(new Face[] { first, second }, shells[0].Faces, "the faces that were given");
            Assert.AreEqual(4, shells[0].OpenEdges.Length, "open edges: the four arcs");
            Assert.IsTrue(shells[0].CheckConsistency(), "consistent");
        }

        /// <summary>
        /// The same with lines: the edge of a plate along two walls which stand on it side by side. The plate stayed a
        /// shell of its own.
        /// </summary>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void a_long_edge_is_connected_to_the_two_short_ones_along_it(bool wallsFirst)
        {
            Face plate = Face.MakeFace(new PlaneSurface(new Plane(GeoPoint.Origin, X, Y)), new BoundingRect(0, 0, 10, 10));
            Face left = Face.MakeFace(new PlaneSurface(new Plane(GeoPoint.Origin, X, Z)), new BoundingRect(0, 0, 4, 5));
            Face right = Face.MakeFace(new PlaneSurface(new Plane(GeoPoint.Origin, X, Z)), new BoundingRect(4, 0, 10, 5));

            Shell[] shells = Make3D.SewFaces(wallsFirst ? new Face[] { left, right, plate } : new Face[] { plate, left, right });

            Assert.AreEqual(1, shells.Length, "shells");
            Assert.AreEqual(3, shells[0].Faces.Length, "faces");
            Assert.AreEqual(5, plate.AllEdges.Length, "edges of the plate: one of the four is split");
            Assert.AreEqual(7, shells[0].OpenEdges.Length, "open edges: three of the plate, two of each wall");
            foreach (Face face in shells[0].Faces) Assert.IsTrue(face.CheckConsistency(), "consistent face");
            Assert.IsTrue(shells[0].CheckConsistency(), "consistent shell");
            Assert.AreEqual(100.0 + 20.0 + 30.0, TriangulatedArea(shells[0]), 1e-6, "area");
        }

        /// <summary>A vertex of the same face or of a closed edge is no reason to split: a box stays a box.</summary>
        [TestMethod]
        public void a_closed_shell_is_sewn_as_before()
        {
            Solid cylinder = Make3D.MakeCylinder(GeoPoint.Origin, 10 * X, 20 * Z);
            Face[] faces = cylinder.Shells[0].Faces.Select(face => (Face)face.Clone()).ToArray();
            int edges = faces.Sum(face => face.AllEdges.Length);

            Shell[] shells = Make3D.SewFaces(faces);

            Assert.AreEqual(1, shells.Length, "shells");
            CollectionAssert.AreEquivalent(faces, shells[0].Faces, "the faces that were given");
            Assert.AreEqual(edges, shells[0].Faces.Sum(face => face.AllEdges.Length), "no edge was split");
            AssertClosed(shells[0], Math.PI * 100 * 20, 2 * Math.PI * 10 * 20 + 2 * Math.PI * 100, "cylinder");
        }
    }
}
