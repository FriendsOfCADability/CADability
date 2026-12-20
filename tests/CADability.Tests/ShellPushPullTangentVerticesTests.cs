using System;
using System.Linq;
using CADability.GeoObject;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CADability.Tests
{
    /// <summary>
    /// <see cref="ShellExtensions.PushPull"/> at vertices where not exactly three faces meet in three edges: vertices whose
    /// faces are all moved and tangential there (a sphere without poles has two edges at each vertex, a torus four) and
    /// poles (the poles of a sphere, the apex of a cone). The vertex is the offset of the old vertex, a pole stays a pole.
    /// </summary>
    [TestClass]
    public class ShellPushPullTangentVerticesTests
    {
        private const double radius = 20.0;

        private static void AssertClosedAndConsistent(Shell shell, Shell original)
        {
            Assert.AreEqual(0, shell.OpenEdgesExceptPoles.Length, "the shell has open edges");
            Assert.IsTrue(shell.CheckConsistency(), "the shell is not consistent");
            Assert.AreEqual(original.Faces.Length, shell.Faces.Length, "the number of faces has changed");
            Assert.AreEqual(original.Edges.Length, shell.Edges.Length, "the number of edges has changed");
            Assert.AreEqual(original.Vertices.Length, shell.Vertices.Length, "the number of vertices has changed");
            foreach (Edge edge in shell.Edges)
            {
                if (edge.Curve3D == null) continue; // a pole
                Assert.IsTrue((edge.Curve3D.StartPoint | edge.Vertex1.Position) < 1e-6 && (edge.Curve3D.EndPoint | edge.Vertex2.Position) < 1e-6, "an edge does not connect its vertices");
                foreach (Face face in new[] { edge.PrimaryFace, edge.SecondaryFace })
                {   // the 2d curves describe the 3d curve, in the direction of the face
                    for (int i = 0; i <= 4; i++)
                    {
                        double pos = i / 4.0;
                        GeoPoint on3d = edge.Curve3D.PointAt(edge.Forward(face) ? pos : 1 - pos);
                        GeoPoint on2d = face.Surface.PointAt(edge.Curve2D(face).PointAt(pos));
                        Assert.IsTrue((on3d | on2d) < 1e-6, $"a 2d curve is {on3d | on2d} off its edge");
                    }
                }
            }
        }

        private static Shell Clone(Shell shell) => shell.Clone() as Shell;

        /// <summary>
        /// The whole sphere grows or shrinks by the distance, whichever face is picked: the other face has the same surface.
        /// The sphere with poles has two vertices with two seams and two poles each, the sphere without poles four vertices
        /// with two edges each. Both returned false.
        /// </summary>
        [TestMethod]
        [DataRow(true, 3.0)]
        [DataRow(true, -3.0)]
        [DataRow(true, -19.0)]
        [DataRow(false, 3.0)]
        [DataRow(false, -3.0)]
        [DataRow(false, -19.0)]
        public void pushing_a_sphere_changes_its_radius(bool withPoles, double distance)
        {
            Shell original = (withPoles ? Make3D.MakeSphere(GeoPoint.Origin, radius) : Make3D.MakeSphereWithoutPoles(GeoPoint.Origin, radius)).Shells[0];
            Shell shell = Clone(original);
            Assert.IsTrue(shell.PushPull([shell.Faces[0]], distance));
            AssertClosedAndConsistent(shell, original);
            double r = radius + distance;
            foreach (Face face in shell.Faces) Assert.AreEqual(r, (face.Surface as SphericalSurface).RadiusX, 1e-9);
            foreach (Vertex vtx in shell.Vertices) Assert.AreEqual(r, vtx.Position | GeoPoint.Origin, 1e-9, "a vertex is not on the sphere");
            foreach (Edge edge in shell.Edges.Where(e => e.Curve3D != null))
            {   // exact arcs, also where the 2d curve is no line (the seams of the sphere without poles)
                Assert.IsInstanceOfType(edge.Curve3D, typeof(Ellipse));
                for (int i = 0; i <= 8; i++) Assert.AreEqual(r, edge.Curve3D.PointAt(i / 8.0) | GeoPoint.Origin, 1e-9, "an edge is not on the sphere");
            }
            Assert.AreEqual(withPoles ? 4 : 0, shell.Edges.Count(e => e.Curve3D == null), "the poles");
            double expected = 4.0 / 3.0 * Math.PI * r * r * r;
            Assert.AreEqual(expected, shell.Volume(0.001), expected * 1e-4);
        }

        /// <summary>A sphere cannot be pushed in by its radius or more: nothing happens and the shell stays as it is.</summary>
        [TestMethod]
        [DataRow(true, -20.0)]
        [DataRow(true, -25.0)]
        [DataRow(false, -20.0)]
        [DataRow(false, -25.0)]
        public void pushing_a_sphere_beyond_its_centre_is_rejected(bool withPoles, double distance)
        {
            Shell shell = (withPoles ? Make3D.MakeSphere(GeoPoint.Origin, radius) : Make3D.MakeSphereWithoutPoles(GeoPoint.Origin, radius)).Shells[0];
            Assert.IsFalse(shell.PushPull([shell.Faces[0]], distance));
            foreach (Face face in shell.Faces) Assert.AreEqual(radius, (face.Surface as SphericalSurface).RadiusX, 1e-12);
            foreach (Vertex vtx in shell.Vertices) Assert.AreEqual(radius, vtx.Position | GeoPoint.Origin, 1e-12);
        }

        /// <summary>
        /// The four faces of a torus meet in four vertices with four edges each, all tangential: the tube gets thicker or
        /// thinner around the same circle.
        /// </summary>
        [TestMethod]
        [DataRow(2.0)]
        [DataRow(-2.0)]
        public void pushing_a_torus_changes_its_minor_radius(double distance)
        {
            Shell original = Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 20, 5).Shells[0];
            Shell shell = Clone(original);
            Assert.IsTrue(shell.PushPull([shell.Faces[0]], distance));
            AssertClosedAndConsistent(shell, original);
            double minor = 5 + distance;
            foreach (Face face in shell.Faces) Assert.AreEqual(minor, (face.Surface as ToroidalSurface).MinorRadius, 1e-9);
            foreach (Vertex vtx in shell.Vertices)
            {   // on the tube: the distance to the circle of radius 20 in the plane z = 0
                GeoPoint p = vtx.Position;
                Assert.AreEqual(minor, Math.Sqrt(Math.Pow(Math.Sqrt(p.x * p.x + p.y * p.y) - 20, 2) + p.z * p.z), 1e-9, "a vertex is not on the torus");
            }
            double expected = 2 * Math.PI * 20 * Math.PI * minor * minor;
            Assert.AreEqual(expected, shell.Volume(0.001), expected * 1e-4);
        }

        [TestMethod]
        public void pushing_a_torus_beyond_its_circle_is_rejected()
        {
            Shell shell = Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 20, 5).Shells[0];
            Assert.IsFalse(shell.PushPull([shell.Faces[0]], -5.0));
            Assert.IsFalse(shell.PushPull([shell.Faces[0]], -7.0));
            foreach (Face face in shell.Faces) Assert.AreEqual(5.0, (face.Surface as ToroidalSurface).MinorRadius, 1e-12);
        }

        private static Shell ConeWithApex() => Make3D.MakeCone(GeoPoint.Origin, GeoVector.XAxis, 20 * GeoVector.ZAxis, 10, 0).Shells[0];

        /// <summary>
        /// The mantle of a cone with its apex (radius 10, height 20): the apex is a pole of both halves of the mantle and
        /// moves along the axis by distance / sin(half angle), the base plane stays, so the result is the similar cone
        /// with the height 20 + distance / sin(half angle).
        /// </summary>
        [TestMethod]
        [DataRow(2.0)]
        [DataRow(-2.0)]
        public void pushing_the_mantle_of_a_cone_moves_its_apex_along_the_axis(double distance)
        {
            Shell original = ConeWithApex();
            Shell shell = Clone(original);
            Assert.IsTrue(shell.PushPull(shell.Faces.Where(f => f.Surface is ConicalSurface).Take(1), distance));
            AssertClosedAndConsistent(shell, original);
            double height = 20 + distance * Math.Sqrt(500) / 10; // sin(half angle) = 10 / sqrt(10² + 20²)
            Vertex apex = shell.Vertices.Single(v => v.Edges.Any(e => e.Curve3D == null));
            Assert.IsTrue((apex.Position | new GeoPoint(0, 0, height)) < 1e-9, "the apex");
            Assert.AreEqual(2, shell.Edges.Count(e => e.Curve3D == null), "the poles");
            double baseRadius = height / 2;
            foreach (Vertex vtx in shell.Vertices.Where(v => v != apex)) Assert.AreEqual(baseRadius, vtx.Position | GeoPoint.Origin, 1e-9, "a vertex of the base");
            double expected = Math.PI * baseRadius * baseRadius * height / 3;
            Assert.AreEqual(expected, shell.Volume(0.001), expected * 1e-4);
        }

        /// <summary>
        /// The same on the offset of a cone or a sphere. There the halves share their pole edge: <see cref="Shell.ConnectFaces"/>
        /// merges the pole edges of two faces at the same pole into one edge with both faces, while <see cref="Make3D"/>
        /// leaves each half its own open pole edge. PushPull took only the open one as a pole and returned false.
        /// </summary>
        [TestMethod]
        [DataRow(1.0)]
        [DataRow(-1.0)]
        public void pushing_the_mantle_of_an_offset_cone_moves_its_apex(double distance)
        {
            Shell[] offset = ConeWithApex().GetOffset(-2.0);
            Assert.AreEqual(1, offset.Length);
            Shell original = offset[0];
            Assert.AreEqual(1, original.Edges.Count(e => e.Curve3D == null && e.SecondaryFace != null), "one pole edge with both halves of the mantle: this test has lost its subject");
            Shell shell = Clone(original);
            Assert.IsTrue(shell.PushPull(shell.Faces.Where(f => f.Surface is ConicalSurface).Take(1), distance));
            AssertClosedAndConsistent(shell, original);
            // the offset is the similar cone on the plane z = 2, smaller by the radius of the inscribed sphere
            double inRadius = 10 * 20 / (10 + Math.Sqrt(500));
            double height = 20 * (1 - 2 / inRadius) + distance * Math.Sqrt(500) / 10;
            Vertex apex = shell.Vertices.Single(v => v.Edges.Any(e => e.Curve3D == null));
            Assert.IsTrue((apex.Position | new GeoPoint(0, 0, 2 + height)) < 1e-9, "the apex");
            foreach (Edge pole in shell.Edges.Where(e => e.Curve3D == null))
            {
                foreach (Face face in new[] { pole.PrimaryFace, pole.SecondaryFace })
                {   // the pole of each of its faces is at the apex, from end to end
                    var c2d = pole.Curve2D(face);
                    for (int i = 0; i <= 2; i++) Assert.IsTrue((face.Surface.PointAt(c2d.PointAt(i / 2.0)) | apex.Position) < 1e-9, "a pole is not at the apex");
                    Assert.IsTrue(Math.Abs(c2d.EndPoint.x - c2d.StartPoint.x) > 3, "a pole does not span its face");
                }
            }
            double baseRadius = height / 2;
            double expected = Math.PI * baseRadius * baseRadius * height / 3;
            Assert.AreEqual(expected, shell.Volume(0.001), expected * 1e-4);
        }

        [TestMethod]
        [DataRow(3.0)]
        [DataRow(-3.0)]
        public void pushing_an_offset_sphere_changes_its_radius(double distance)
        {
            Shell[] offset = Make3D.MakeSphere(GeoPoint.Origin, radius).Shells[0].GetOffset(-2.0);
            Assert.AreEqual(1, offset.Length);
            Shell original = offset[0];
            Assert.IsTrue(original.Edges.Any(e => e.Curve3D == null && e.SecondaryFace != null), "a pole edge with two faces: this test has lost its subject");
            Shell shell = Clone(original);
            Assert.IsTrue(shell.PushPull([shell.Faces[0]], distance));
            AssertClosedAndConsistent(shell, original);
            double r = radius - 2.0 + distance;
            foreach (Face face in shell.Faces) Assert.AreEqual(r, (face.Surface as SphericalSurface).RadiusX, 1e-9);
            foreach (Vertex vtx in shell.Vertices) Assert.AreEqual(r, vtx.Position | GeoPoint.Origin, 1e-9, "a vertex is not on the sphere");
            double expected = 4.0 / 3.0 * Math.PI * r * r * r;
            Assert.AreEqual(expected, shell.Volume(0.001), expected * 1e-4);
        }

        /// <summary>The base of the cone: the apex is not touched, the cone gets longer at its base.</summary>
        [TestMethod]
        public void pulling_the_base_of_a_cone_with_apex()
        {
            Shell original = ConeWithApex();
            Shell shell = Clone(original);
            Assert.IsTrue(shell.PushPull(shell.Faces.Where(f => f.Surface is PlaneSurface), 4.0));
            AssertClosedAndConsistent(shell, original);
            double expected = Math.PI * 12 * 12 * 24 / 3;
            Assert.AreEqual(expected, shell.Volume(0.001), expected * 1e-4);
        }

        /// <summary>
        /// A vertex where faces meet at an angle and not three of them is still rejected: the apex of a pyramid with four
        /// sides. The offsets of its faces do not pass through a common point of the old edges' topology.
        /// </summary>
        [TestMethod]
        public void a_vertex_of_four_faces_at_an_angle_is_rejected()
        {
            Solid box = Make3D.MakeBox(new GeoPoint(-10, -10, 0), 20 * GeoVector.XAxis, 20 * GeoVector.YAxis, 20 * GeoVector.ZAxis);
            Solid pyramid = box;
            foreach ((GeoVector n, GeoPoint p) in new[] { (new GeoVector(2, 0, 1), new GeoPoint(0, 0, 20)), (new GeoVector(-2, 0, 1), new GeoPoint(0, 0, 20)), (new GeoVector(0, 2, 1), new GeoPoint(0, 0, 20)), (new GeoVector(0, -1, 1), new GeoPoint(0, 0, 20)) })
            {
                Plane pln = new Plane(p, n);
                Solid cutter = Make3D.MakeBox(pln.Location - 100 * pln.DirectionX - 100 * pln.DirectionY, 200 * pln.DirectionX, 200 * pln.DirectionY, 200 * pln.Normal);
                Solid[] cut = Solid.Subtract(pyramid, cutter);
                Assert.AreEqual(1, cut.Length);
                pyramid = cut[0];
            }
            Shell shell = pyramid.Shells[0];
            Vertex apex = shell.Vertices.Single(v => (v.Position | new GeoPoint(0, 0, 20)) < 1e-6);
            Assert.AreEqual(4, apex.Edges.Length, "the apex of the pyramid");
            double volume = shell.Volume(0.001);
            Assert.IsFalse(shell.PushPull(shell.Faces.Where(f => f.Vertices.Contains(apex)), 1.0));
            Assert.AreEqual(volume, shell.Volume(0.001), 1e-9);
        }

        /// <summary>
        /// <c>MakeHollow</c> of a cone with its apex whose mantle is open: the mantle is pushed out by the wall first, which
        /// failed at the apex. What is left is the base as a disc of the thickness of the wall, as for the frustum.
        /// </summary>
        [TestMethod]
        public void make_hollow_of_a_cone_with_apex_with_an_open_mantle()
        {
            Shell shell = ConeWithApex();
            Shell[] hollow = shell.MakeHollow(shell.Faces.Where(f => f.Surface is ConicalSurface).Take(1), 2.0);
            Assert.AreEqual(1, hollow.Length);
            Assert.AreEqual(0, hollow[0].OpenEdgesExceptPoles.Length, "the result has open edges");
            // the frustum between z = 0 (radius 10) and z = 2 (radius 9)
            double expected = Math.PI * 2 / 3 * (100 + 90 + 81);
            Assert.AreEqual(expected, hollow[0].Volume(0.001), expected * 1e-4);
        }

        /// <summary>
        /// The base of the cone open: a funnel closed at its apex. The cavity is the similar cone whose mantle is 2 further
        /// in, with its apex at 20 - 2 * sqrt(5) and the radius of half its height at the base. This did not depend on the
        /// apex in <c>PushPull</c> (only the base is pulled) and is kept as it was. The volume was 50.7 too large as long as
        /// the offset of a cone with its apex came without pole edges (see <see cref="ConeApexOffsetTests"/>).
        /// </summary>
        [TestMethod]
        public void make_hollow_of_a_cone_with_apex_with_an_open_base()
        {
            Shell shell = ConeWithApex();
            Shell[] hollow = shell.MakeHollow(shell.Faces.Where(f => f.Surface is PlaneSurface), 2.0);
            Assert.AreEqual(1, hollow.Length);
            Assert.AreEqual(0, hollow[0].OpenEdgesExceptPoles.Length, "the result has open edges");
            double innerHeight = 20 - 2 * Math.Sqrt(5);
            Assert.AreEqual(1, hollow[0].Vertices.Count(v => (v.Position | new GeoPoint(0, 0, innerHeight)) < 1e-6), "the apex of the cavity");
            Assert.AreEqual(1, hollow[0].Vertices.Count(v => (v.Position | new GeoPoint(0, 0, 20)) < 1e-6), "the apex of the cone");
            Assert.AreEqual(2, hollow[0].Vertices.Count(v => Math.Abs(v.Position.z) < 1e-6 && Math.Abs((v.Position | GeoPoint.Origin) - innerHeight / 2) < 1e-6), "the rim of the cavity");
            Assert.AreEqual(2, hollow[0].Vertices.Count(v => Math.Abs(v.Position.z) < 1e-6 && Math.Abs((v.Position | GeoPoint.Origin) - 10) < 1e-6), "the rim of the cone");
            double expected = Math.PI * 100 * 20 / 3 - Math.PI * innerHeight * innerHeight * innerHeight / 12;
            Assert.AreEqual(expected, hollow[0].Volume(0.001), expected * 1e-4);
        }

        /// <summary>
        /// An open face of a sphere or a torus opens the whole solid, because every face with the same surface is open as
        /// well: nothing is left, as for a cylinder with its mantle and both planes open.
        /// </summary>
        [TestMethod]
        [DataRow("sphere")]
        [DataRow("sphere without poles")]
        [DataRow("torus")]
        [DataRow("cylinder")]
        public void make_hollow_with_all_faces_open_leaves_nothing(string name)
        {
            Shell shell = name switch
            {
                "sphere" => Make3D.MakeSphere(GeoPoint.Origin, radius).Shells[0],
                "sphere without poles" => Make3D.MakeSphereWithoutPoles(GeoPoint.Origin, radius).Shells[0],
                "torus" => Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 20, 5).Shells[0],
                _ => Make3D.MakeCylinder(GeoPoint.Origin, 10 * GeoVector.XAxis, 20 * GeoVector.ZAxis).Shells[0],
            };
            Face[] open = name == "cylinder" ? shell.Faces : [shell.Faces[0]];
            Assert.AreEqual(0, shell.MakeHollow(open, 2.0).Length);
        }
    }
}
