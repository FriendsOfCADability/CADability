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
