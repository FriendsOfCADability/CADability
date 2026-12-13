using CADability.GeoObject;
using System.Text.RegularExpressions;
using Path = System.IO.Path;

namespace CADability.Tests
{
    /// <summary>
    /// #416, finding 16: subtracting a solid that lies inside another one without touching it returned the first solid
    /// unchanged, the hole was lost. The result is the first solid with the second one as a cavity now, the second entry
    /// of <see cref="Solid.Shells"/>, whose faces point into the cavity. STEP writes and reads it as BREP_WITH_VOIDS; the
    /// import dropped the voids before.
    /// </summary>
    [TestClass]
    public class SubtractCavityTests
    {
        private static Solid Box(double x, double y, double z, double d)
            => Make3D.MakeBox(new GeoPoint(x, y, z), d * GeoVector.XAxis, d * GeoVector.YAxis, d * GeoVector.ZAxis);

        private static void AssertCavity(Solid solid, double volume, string what)
        {
            Assert.AreEqual(2, solid.Shells.Length, $"{what}: the outer shell and the cavity");
            Assert.AreEqual(1000.0, solid.Shells[0].Volume(0.01), 1e-6, $"{what}: the outer shell");
            Assert.IsTrue(solid.Shells[1].Volume(0.01) < 0.0, $"{what}: the faces of the cavity point into it");
            Assert.AreEqual(volume, solid.Volume(0.01), volume * 1e-3, $"{what}: volume of the triangulation");
            Assert.AreEqual(volume, solid.Shells.Sum(s => ShellMetrics.IntegratedVolume(s, 0.01)), volume * 1e-9, $"{what}: integrated volume");
        }

        [TestMethod]
        public void a_solid_inside_another_one_becomes_a_cavity()
        {
            Solid outer = Box(0, 0, 0, 10);
            foreach ((Solid inner, double volume) in new[] { (Box(2, 2, 2, 6), 1000.0 - 216.0), (Make3D.MakeSphere(new GeoPoint(5, 5, 5), 3), 1000.0 - 4.0 / 3.0 * Math.PI * 27.0) })
            {
                Solid[] res = Solid.Subtract(outer, inner);
                Assert.AreEqual(1, res.Length);
                AssertCavity(res[0], volume, inner.Shells[0].Faces[0].Surface.GetType().Name);
                Assert.IsTrue(inner.Shells[0].Volume(0.01) > 0.0, "the subtracted solid is not changed");
                Assert.AreEqual(1, outer.Shells.Length, "the first solid is not changed");
            }
        }

        /// <summary>
        /// A sphere inside a box, whose pole is 1e-6 or 1e-5 above the bottom of the box, i.e. within the precision of the operation
        /// but not touching (boolean sweep, sphere-box/inside-on-the-bottom). The merge of ShapeIt's kernel took the end of the seam
        /// at the pole as an intersection with the bottom (Face.AddCurveEndsOnSurface), so the sphere was taken as touching the inside
        /// of the box, and the box was returned unchanged. BRepOperation only adds such ends where they are tangential contacts with
        /// an overlapping face; ShapeIt's BooleanOperation still gets them.
        /// </summary>
        [TestMethod]
        [DataRow(1e-6)]
        [DataRow(1e-5)]
        public void a_sphere_whose_pole_is_within_the_precision_above_the_bottom_becomes_a_cavity(double gap)
        {
            Solid outer = Box(0, 0, 0, 10);
            Solid inner = Make3D.MakeSphere(new GeoPoint(5, 5, 4 + gap), 4);
            Solid[] res = Solid.Subtract(outer, inner);
            Assert.AreEqual(1, res.Length);
            AssertCavity(res[0], 1000.0 - 4.0 / 3.0 * Math.PI * 64.0, $"gap {gap}");

            Face bottom = outer.Shells[0].Faces.Single(f => f.Surface is PlaneSurface && Math.Abs(f.Surface.PointAt(f.Area.GetExtent().GetCenter()).z) < 1e-9);
            Edge seam = inner.Shells[0].Edges.First(e => e.Curve3D != null && Math.Min(e.Curve3D.StartPoint.z, e.Curve3D.EndPoint.z) < 1e-4);
            double precision = 1e-5;
            bottom.IntersectAndPosition(seam, out GeoPoint[] ip, out _, out _, out _, precision);
            Assert.AreEqual(0, ip.Length, "the pole is no intersection for BRepOperation");
            bottom.IntersectAndPosition(seam, out ip, out _, out _, out _, precision, true);
            Assert.AreEqual(1, ip.Length, "BooleanOperation gets the pole as an end of the edge on the face");
        }

        /// <summary>
        /// A solid inside a box which touches the hull of the box from inside in a line or a point, or which is closer to it than
        /// the precision of the operation (boolean sweep, cylinder-box/inside-on-the-bottom at 0, -1e-7 and -3e-7,
        /// sphere-box/inside-on-the-bottom at 0). The box was returned unchanged there, although a gap of 1e-7 and an overlap of
        /// 1e-6 both gave the box with a cavity: the volume of the subtracted solid was lost in a band of offsets far below the
        /// precision. Such a contact is a cavity too.
        /// </summary>
        [TestMethod]
        [DataRow("cylinder lying on the bottom", 0.0)]
        [DataRow("cylinder lying on the bottom", -1e-7)]
        [DataRow("cylinder lying on the bottom", -3e-7)]
        [DataRow("cylinder lying on the bottom", 1e-7)]
        [DataRow("cylinder lying under the top", 0.0)]
        [DataRow("sphere on the bottom", 0.0)]
        [DataRow("sphere on the bottom", -1e-7)]
        [DataRow("sphere in an edge", 0.0)]
        [DataRow("box standing on an edge", 0.0)]
        [DataRow("cone standing on its tip", 0.0)]
        public void a_solid_touching_the_hull_from_inside_in_a_line_or_a_point_becomes_a_cavity(string what, double d)
        {
            double s = Math.Sqrt(0.5);
            (Solid inner, double volume) = what switch
            {
                "cylinder lying on the bottom" => (Make3D.MakeCylinder(new GeoPoint(2, 5, 3 + d), 3 * GeoVector.ZAxis, 6 * GeoVector.XAxis), 54.0 * Math.PI),
                "cylinder lying under the top" => (Make3D.MakeCylinder(new GeoPoint(2, 5, 7 - d), 3 * GeoVector.ZAxis, 6 * GeoVector.XAxis), 54.0 * Math.PI),
                "sphere on the bottom" => (Make3D.MakeSphere(new GeoPoint(5, 5, 4 + d), 4), 256.0 * Math.PI / 3.0),
                "sphere in an edge" => (Make3D.MakeSphere(new GeoPoint(4, 5, 4), 4), 256.0 * Math.PI / 3.0),
                "box standing on an edge" => (Make3D.MakeBox(new GeoPoint(2, 5, 0), 6 * GeoVector.XAxis, 4 * new GeoVector(0, s, s), 4 * new GeoVector(0, -s, s)), 96.0),
                "cone standing on its tip" => (Make3D.MakeCone(new GeoPoint(5, 5, 6), GeoVector.XAxis, -6 * GeoVector.ZAxis, 3, 0), 18.0 * Math.PI),
                _ => throw new ArgumentException(what),
            };
            Solid outer = Box(0, 0, 0, 10);
            Solid[] res = Solid.Subtract(outer, inner);
            Assert.AreEqual(1, res.Length);
            AssertCavity(res[0], 1000.0 - volume, $"{what}, d = {d}");
            Assert.AreEqual(0, res[0].Shells.Sum(sh => sh.OpenEdgesExceptPoles.Length), "no open edges");
            Assert.AreEqual(1, outer.Shells.Length, "the first solid is not changed");
        }

        /// <summary>
        /// A solid inside a box which touches the hull in a face is no cavity: the common face opens a pocket, and the result
        /// has a single shell.
        /// </summary>
        [TestMethod]
        public void a_solid_touching_the_hull_from_inside_in_a_face_opens_a_pocket()
        {
            Solid[] res = Solid.Subtract(Box(0, 0, 0, 10), Make3D.MakeCylinder(new GeoPoint(5, 5, 0), 3 * GeoVector.XAxis, 6 * GeoVector.ZAxis));
            Assert.AreEqual(1, res.Length);
            Assert.AreEqual(1, res[0].Shells.Length, "a pocket, not a cavity");
            Assert.AreEqual(1000.0 - 54.0 * Math.PI, res[0].Volume(1e-3), 1e-2);
        }

        [TestMethod]
        public void a_cavity_survives_a_step_round_trip()
        {
            Solid solid = Solid.Subtract(Box(0, 0, 0, 10), Box(2, 2, 2, 6)).Single();
            Project project = Project.CreateSimpleProject();
            project.GetActiveModel().Add(solid);
            string dir = Path.Combine(Path.GetTempPath(), "CADabilityTests");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "box_with_cavity.stp");
            if (File.Exists(file)) File.Delete(file);
            new ExportStep().WriteToFile(file, project);

            string text = File.ReadAllText(file);
            Assert.AreEqual(1, Regex.Matches(text, @"=\s*BREP_WITH_VOIDS\s*\(").Count, "a BREP_WITH_VOIDS");
            Assert.AreEqual(0, Regex.Matches(text, @"=\s*MANIFOLD_SOLID_BREP\s*\(").Count, "no MANIFOLD_SOLID_BREP");
            Assert.AreEqual(1, Regex.Matches(text, @"=\s*ORIENTED_CLOSED_SHELL\s*\([^;]*\.F\.\s*\)").Count, "the void, oriented .F.");

            Project read = Project.ReadFromFile(file, "stp");
            Solid[] solids = read.GetActiveModel().AllObjects.OfType<Solid>().ToArray();
            Assert.AreEqual(1, solids.Length);
            AssertCavity(solids[0], 784.0, "after the round trip");
        }
    }
}
