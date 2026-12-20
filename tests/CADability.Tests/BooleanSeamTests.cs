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

        private static Solid Cylinder(GeoPoint baseCentre, GeoVector radius, GeoVector height) => Make3D.MakeCylinder(baseCentre, radius, height);

        private static Solid[] Operate(Solid a, Solid b, string operation)
        {
            switch (operation)
            {
                case "A-B": return Solid.Subtract(a, b);
                case "B-A": return Solid.Subtract(b, a);
                case "intersection": return Solid.Intersect(a, b);
                default:
                    Solid union = Solid.Unite(a, b);
                    return union == null ? new Solid[0] : new[] { union };
            }
        }

        /// <summary>The edges of all shells of the result lie on their faces, and the meshes of the faces meet. Returns the volume.</summary>
        private static double AssertSeamsClosed(Solid[] result)
        {
            Assert.IsNotNull(result);
            Assert.IsTrue(result.Length > 0, "no result");
            double volume = 0.0;
            foreach (Solid solid in result)
            {
                foreach (Shell shell in solid.Shells)
                {
                    Assert.AreEqual(0, shell.OpenEdgesExceptPoles.Length, "open edges");
                    Assert.AreEqual(0.0, SeamDeviation(shell), 1e-9, "edges off their faces");
                    Assert.AreEqual(0.0, VolumeSpread(shell, 1e-4), 1e-6, "the volume depends on the reference point");
                }
                volume += solid.Volume(1e-4);
            }
            return volume;
        }

        /// <summary>
        /// Two crossing cylinders whose radii differ by less than the precision of the operation (2e-5) are intersected like
        /// cylinders of the same radius, in ellipses. These lie on one of the cylinders only: the edges were up to the
        /// difference off the faces of the other one, and the volume of the result depended on the reference point by up to
        /// 4e-3. The faces of one cylinder take the radius of the other one now.
        /// </summary>
        [TestMethod]
        [DataRow(1e-5, "A-B", 904.1297)]
        [DataRow(1e-5, "B-A", 904.1297)]
        [DataRow(1e-5, "intersection", 666.6667)]
        [DataRow(1e-5, "union", 2474.926)]
        [DataRow(-1e-5, "A-B", 904.1297)]
        [DataRow(-1e-5, "B-A", 904.1297)]
        [DataRow(-1e-5, "intersection", 666.6667)]
        [DataRow(-1e-5, "union", 2474.926)]
        [DataRow(1e-6, "intersection", 666.6667)]
        [DataRow(-1e-6, "union", 2474.926)]
        [DataRow(3e-7, "A-B", 904.1297)]
        [DataRow(-3e-7, "B-A", 904.1297)]
        [DataRow(1e-7, "intersection", 666.6667)]
        public void crossing_cylinders_of_almost_the_same_radius_meet_in_edges_on_both(double difference, string operation, double expectedVolume)
        {
            Solid a = Cylinder(new GeoPoint(0, 0, -10), 5 * GeoVector.XAxis, 20 * GeoVector.ZAxis);
            Solid b = Cylinder(new GeoPoint(-10, 0, 0), (5 + difference) * GeoVector.YAxis, 20 * GeoVector.XAxis);
            double volume = AssertSeamsClosed(Operate(a, b, operation));
            // the faces of the cylinders (1257 together) move by the difference at most
            Assert.AreEqual(expectedVolume, volume, 1e-3 + 1300 * Math.Abs(difference), "volume");
        }

        /// <summary>
        /// Two cylinders of the same radius whose axes are parallel and less than the precision apart are the same cylinder for
        /// the operation. The result had a half of each, with the line between them on one of the two.
        /// </summary>
        [TestMethod]
        [DataRow(1e-5, "intersection", 250 * Math.PI)]
        [DataRow(-1e-5, "union", 500 * Math.PI)]
        [DataRow(1e-6, "union", 500 * Math.PI)]
        [DataRow(-3e-7, "intersection", 250 * Math.PI)]
        public void cylinders_with_almost_the_same_axis_become_one_cylinder(double apart, string operation, double expectedVolume)
        {
            Solid a = Cylinder(GeoPoint.Origin, 5 * GeoVector.XAxis, 10 * GeoVector.ZAxis);
            Solid b = Cylinder(new GeoPoint(apart, 0, -5), 5 * GeoVector.XAxis, 20 * GeoVector.ZAxis);
            double volume = AssertSeamsClosed(Operate(a, b, operation));
            Assert.AreEqual(expectedVolume, volume, 1e-3 + 700 * Math.Abs(apart), "volume");
        }

        /// <summary>
        /// A cylinder united with a longer and slightly thinner one on the same axis: the circles between them were those of
        /// the thicker cylinder, off the thinner one by the difference of the radii.
        /// </summary>
        [TestMethod]
        [DataRow(-1e-5)]
        [DataRow(-1e-6)]
        [DataRow(-1e-7)]
        public void a_cylinder_united_with_a_slightly_thinner_one_on_the_same_axis_has_one_radius(double difference)
        {
            Solid a = Cylinder(GeoPoint.Origin, 5 * GeoVector.XAxis, 10 * GeoVector.ZAxis);
            Solid b = Cylinder(new GeoPoint(0, 0, -5), (5 + difference) * GeoVector.XAxis, 20 * GeoVector.ZAxis);
            double volume = AssertSeamsClosed(Operate(a, b, "union"));
            Assert.AreEqual(500 * Math.PI, volume, 1e-3 + 700 * Math.Abs(difference), "volume");
        }

        /// <summary>
        /// Where the whole face of one solid is taken as coincident with a face of the other one, the result kept the surface of
        /// one of them and the edges of the other one: the circles of a cone were off the cone, the circles of a torus off the
        /// torus and the meridians of a sphere off the sphere, although their vertices were on it.
        /// </summary>
        [TestMethod]
        [DataRow("cone", -1e-5, "union")]
        [DataRow("cone", 1e-6, "intersection")]
        [DataRow("torus", -1e-5, "union")]
        [DataRow("torus", 1e-6, "intersection")]
        [DataRow("sphere", 1e-5, "union")]
        [DataRow("sphere", -1e-6, "intersection")]
        public void the_edges_of_a_solid_almost_coincident_with_another_one_lie_on_its_faces(string kind, double difference, string operation)
        {
            Solid a, b;
            switch (kind)
            {
                case "cone":
                    a = Make3D.MakeCone(GeoPoint.Origin, GeoVector.XAxis, 10 * GeoVector.ZAxis, 5, 2);
                    b = Make3D.MakeCone(GeoPoint.Origin, GeoVector.XAxis, 10 * GeoVector.ZAxis, 5 + difference, 2 + difference);
                    break;
                case "torus":
                    a = Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 3, 1);
                    b = Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 3, 1 + difference);
                    break;
                default:
                    a = Make3D.MakeSphere(GeoPoint.Origin, 5);
                    b = Make3D.MakeSphere(GeoPoint.Origin, 5 + difference);
                    break;
            }
            AssertSeamsClosed(Operate(a, b, operation));
        }

        /// <summary>
        /// The 2d curve of an arc of the ellipse in which a plane cuts a cylinder is a sine curve. Its phase was calculated with
        /// an arc cosine, which loses half of the digits where the arc starts at a zero of the sine (at an end of the minor axis
        /// of the ellipse): the 2d curve of a quarter of the ellipse was 5e-8 off the ellipse.
        /// </summary>
        [TestMethod]
        [DataRow(0.0, 0.5)]
        [DataRow(0.5, 0.5)]
        [DataRow(1.0, 0.5)]
        [DataRow(1.5, 0.5)]
        [DataRow(0.5, -0.5)]
        [DataRow(2.0, -0.5)]
        [DataRow(0.25, 0.8)]
        public void the_2d_curve_of_an_arc_of_a_planar_section_of_a_cylinder_follows_the_arc(double startInPi, double sweepInPi)
        {
            CylindricalSurface cylinder = new CylindricalSurface(GeoPoint.Origin, 5 * GeoVector.XAxis, 5 * GeoVector.YAxis, GeoVector.ZAxis);
            Ellipse arc = Ellipse.Construct();
            arc.SetEllipseArcCenterAxis(GeoPoint.Origin, new GeoVector(5, 0, 5), new GeoVector(0, 5, 0), startInPi * Math.PI, sweepInPi * Math.PI);
            ICurve2D projected = cylinder.GetProjectedCurve(arc, 0.0);
            Assert.IsNotNull(projected);
            for (int i = 0; i <= 16; i++)
            {
                GeoPoint onSurface = cylinder.PointAt(projected.PointAt(i / 16.0));
                Assert.AreEqual(0.0, onSurface | arc.PointAt(i / 16.0), 1e-11, "2d curve off the arc at " + (i / 16.0));
            }
        }

        /// <summary>
        /// A cylinder whose axis lies in the top face of a cube within the precision: the two lines in which the halves of the
        /// cylinder meet are taken as the lines where the cylinder cuts the face. Their vertices stayed on the cylinder, off the
        /// face, although the face and the cylinder meet right beside them. No faces are coincident here.
        /// </summary>
        [TestMethod]
        [DataRow(-1e-5, "A-B")]
        [DataRow(1e-5, "intersection")]
        [DataRow(1e-6, "union")]
        [DataRow(-3e-7, "intersection")]
        [DataRow(1e-7, "A-B")]
        public void a_cylinder_with_its_axis_almost_in_a_face_meets_the_face_in_edges_on_both(double above, string operation)
        {
            Solid cube = Box(0, 0, 0, 10, 10, 10);
            Solid cylinder = Cylinder(new GeoPoint(-5, 5, 10 + above), 3 * GeoVector.YAxis, 20 * GeoVector.XAxis);
            AssertSeamsClosed(Operate(cube, cylinder, operation));
        }

        /// <summary>
        /// Solids which touch in a point within the precision: two spheres from outside, a sphere in a corner of a box and a
        /// sphere in a cylinder of almost the same radius. The vertex made where they touch was between both surfaces.
        /// </summary>
        [TestMethod]
        [DataRow("spheres", -1e-6, "A-B")]
        [DataRow("spheres", 3e-7, "B-A")]
        [DataRow("corner", 3e-7, "A-B")]
        [DataRow("corner", -1e-7, "intersection")]
        [DataRow("in a cylinder", 1e-6, "A-B")]
        [DataRow("in a cylinder", 3e-7, "intersection")]
        public void the_vertex_where_two_solids_touch_in_a_point_lies_on_its_faces(string kind, double d, string operation)
        {
            Solid a, b;
            switch (kind)
            {
                case "spheres":
                    a = Make3D.MakeSphere(GeoPoint.Origin, 5);
                    b = Make3D.MakeSphere(new GeoPoint(10 + d, 0, 0), 5);
                    break;
                case "corner":
                    a = Box(0, 0, 0, 10, 10, 10);
                    b = Make3D.MakeSphere(new GeoPoint(3 + d, 3 + d, 3 + d), 3);
                    break;
                default:
                    a = Cylinder(new GeoPoint(0, 0, -10), 5 * GeoVector.XAxis, 20 * GeoVector.ZAxis);
                    b = Make3D.MakeSphere(GeoPoint.Origin, 5 + d);
                    break;
            }
            AssertSeamsClosed(Operate(a, b, operation));
        }

        /// <summary>
        /// A sphere in a bigger one, touching it from inside within the precision: the difference has a cavity, a shell of its
        /// own, which shared the vertex where they touch with the outer shell. A vertex has one position, so it could lie on one
        /// of the two spheres only.
        /// </summary>
        [TestMethod]
        [DataRow(-1e-6)]
        [DataRow(3e-7)]
        [DataRow(1e-7)]
        public void a_cavity_touching_the_hull_in_a_point_has_a_vertex_of_its_own(double d)
        {
            Solid outer = Make3D.MakeSphere(GeoPoint.Origin, 5);
            Solid inner = Make3D.MakeSphere(new GeoPoint(0.6 * (3 - d), 0, 0.8 * (3 - d)), 2);
            Solid[] result = Solid.Subtract(outer, inner);
            AssertSeamsClosed(result);
            Assert.AreEqual(1, result.Length, "number of solids");
            Assert.AreEqual(2, result[0].Shells.Length, "number of shells");
            HashSet<Vertex> ofFirst = new HashSet<Vertex>(result[0].Shells[0].Vertices);
            foreach (Vertex vertex in result[0].Shells[1].Vertices) Assert.IsFalse(ofFirst.Contains(vertex), "a vertex belongs to both shells");
        }

        /// <summary>A bar 40 x 100 x 20 whose edge along y at x == 0, z == 0 is rounded with the radius 3.</summary>
        private static Solid BarWithRoundedEdge()
        {
            const double r = 3.0;
            Plane xz = new Plane(GeoPoint.Origin, GeoVector.XAxis, GeoVector.ZAxis);
            Ellipse arc = Ellipse.Construct();
            arc.SetArc3Points(new GeoPoint(0, 0, r), new GeoPoint(r - r * Math.Sqrt(0.5), 0, r - r * Math.Sqrt(0.5)), new GeoPoint(r, 0, 0), xz);
            CADability.GeoObject.Path outline = CADability.GeoObject.Path.Construct();
            outline.Set(new ICurve[] {
                Line.TwoPoints(new GeoPoint(r, 0, 0), new GeoPoint(40, 0, 0)),
                Line.TwoPoints(new GeoPoint(40, 0, 0), new GeoPoint(40, 0, 20)),
                Line.TwoPoints(new GeoPoint(40, 0, 20), new GeoPoint(0, 0, 20)),
                Line.TwoPoints(new GeoPoint(0, 0, 20), new GeoPoint(0, 0, r)),
                arc });
            Face profile = Face.MakeFace(new GeoObjectList(outline));
            return (Solid)Make3D.MakePrism(profile, 100 * GeoVector.YAxis, null);
        }

        /// <summary>
        /// A box whose bottom is within the precision of the bottom of a bar with a rounded edge, and which covers the rounding.
        /// Both bottoms are taken as the same plane and disappear where they overlap, but the rounding is left, which is tangent
        /// to the bottom of the bar: the result is split along that tangent line, which the bottom of the box only meets
        /// 2.4e-3 away (1e-6 above) or not at all (below). The bottom of the box takes the plane of the bottom of the bar.
        /// </summary>
        [TestMethod]
        [DataRow(1e-6, "B-A")]
        [DataRow(-1e-6, "B-A")]
        [DataRow(1e-5, "intersection")]
        [DataRow(-3e-7, "B-A")]
        [DataRow(3e-7, "intersection")]
        public void a_box_almost_on_the_plane_a_rounding_is_tangent_to_meets_the_rounding_in_an_edge_on_both(double above, string operation)
        {
            Solid bar = BarWithRoundedEdge();
            Solid box = Box(-1, -50, above, 21, 80, 10);
            AssertSeamsClosed(Operate(bar, box, operation));
        }

        /// <summary>
        /// A plane which is perpendicular to the axis of a cylinder within the angular precision, but not exactly, was cut with
        /// the cylinder in the circle perpendicular to the axis, which is up to the radius times the angle off the plane.
        /// </summary>
        [TestMethod]
        [DataRow(3e-8)]
        [DataRow(5e-7)]
        [DataRow(1e-9)]
        [DataRow(1e-11)]
        [DataRow(0.0)]
        [DataRow(1e-3)]
        public void the_section_of_a_cylinder_with_an_almost_perpendicular_plane_lies_in_the_plane(double tilt)
        {
            CylindricalSurface cylinder = new CylindricalSurface(new GeoPoint(1, 2, 3), 3 * GeoVector.XAxis, 3 * GeoVector.YAxis, GeoVector.ZAxis);
            PlaneSurface plane = new PlaneSurface(new Plane(new GeoPoint(1, 2, 5), new GeoVector(Math.Cos(tilt), 0, Math.Sin(tilt)), new GeoVector(0, Math.Cos(tilt / 2), Math.Sin(tilt / 2))));
            IDualSurfaceCurve[] curves = cylinder.GetPlaneIntersection(plane, 0.5, 2.5, 0, 10, 0.0);
            Assert.AreEqual(1, curves.Length);
            ICurve2D onCylinder = curves[0].Surface1 == cylinder ? curves[0].Curve2D1 : curves[0].Curve2D2;
            ICurve2D onPlane = curves[0].Surface1 == cylinder ? curves[0].Curve2D2 : curves[0].Curve2D1;
            Assert.AreEqual(0.0, cylinder.PointAt(new GeoPoint2D(0.5, cylinder.PositionOf(curves[0].Curve3D.StartPoint).y)) | curves[0].Curve3D.StartPoint, 1e-11, "start");
            Assert.AreEqual(0.0, cylinder.PointAt(new GeoPoint2D(2.5, cylinder.PositionOf(curves[0].Curve3D.EndPoint).y)) | curves[0].Curve3D.EndPoint, 1e-11, "end");
            for (int i = 0; i <= 16; i++)
            {
                GeoPoint p = curves[0].Curve3D.PointAt(i / 16.0);
                Assert.AreEqual(0.0, Distance(plane, p), 1e-11, "3d curve off the plane at " + (i / 16.0));
                Assert.AreEqual(0.0, Distance(cylinder, p), 1e-11, "3d curve off the cylinder at " + (i / 16.0));
                Assert.AreEqual(0.0, cylinder.PointAt(onCylinder.PointAt(i / 16.0)) | p, 1e-11, "2d curve on the cylinder off the 3d curve at " + (i / 16.0));
                Assert.AreEqual(0.0, Distance(curves[0].Curve3D, plane.PointAt(onPlane.PointAt(i / 16.0))), 1e-11, "2d curve on the plane off the 3d curve at " + (i / 16.0));
            }
        }

        private static double Distance(ICurve curve, GeoPoint p) => curve.PointAt(curve.PositionOf(p)) | p;
    }
}
