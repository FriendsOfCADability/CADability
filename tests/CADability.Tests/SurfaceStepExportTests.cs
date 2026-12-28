using CADability.Curve2D;
using CADability.GeoObject;
using CADability.Shapes;
using System.Reflection;
using Path = System.IO.Path;

namespace CADability.Tests
{
    /// <summary>
    /// Surfaces and curves which have no entity in STEP are exported as approximating NURBS surfaces and BSplines (ported from
    /// ShapeIt 4c8ca2f), see <see cref="ISurfaceImpl.Approximate"/>. Before, the export of a face on such a surface threw a
    /// NullReferenceException in <c>Face.IExportStep.Export</c>, e.g. for a screw thread made by <c>Constr3DScrewPath</c> (a
    /// <see cref="HelicalSurface"/>), or a <see cref="SweptCircleSurface"/>. Names are written as escaped STEP strings and
    /// decoded on import (ShapeIt dc50dbd).
    /// </summary>
    [TestClass]
    public class SurfaceStepExportTests
    {
        /// <summary>
        /// The screw thread of the reproduction: a triangle from x=10 to x=12 in the xz-plane, swept around the z-axis in 3 turns
        /// with the pitch 1.5. <c>Make3D.MakeHelicalSolid</c> is internal, it is called like <c>Constr3DScrewPath</c> does.
        /// </summary>
        private static Solid HelicalSolid()
        {
            Path2D triangle = new Path2D(new ICurve2D[]
            {
                new Line2D(new GeoPoint2D(10, 0), new GeoPoint2D(12, 0.6)),
                new Line2D(new GeoPoint2D(12, 0.6), new GeoPoint2D(10, 1.2)),
                new Line2D(new GeoPoint2D(10, 1.2), new GeoPoint2D(10, 0)),
            });
            MethodInfo make = typeof(Make3D).GetMethod("MakeHelicalSolid", BindingFlags.Static | BindingFlags.NonPublic, null,
                new[] { typeof(GeoPoint2D), typeof(GeoVector2D), typeof(Plane), typeof(Path2D), typeof(double), typeof(bool) }, null);
            Assert.IsNotNull(make, "Make3D.MakeHelicalSolid");
            Solid solid = make.Invoke(null, new object[] { GeoPoint2D.Origin, new GeoVector2D(0, 1.5), Plane.XZPlane, triangle, 3.0, true }) as Solid;
            Assert.IsNotNull(solid, "the helical solid");
            return solid;
        }

        private static string TempFile(string name)
        {
            string dir = Path.Combine(Path.GetTempPath(), "CADabilityTests");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, name + ".stp");
            if (File.Exists(file)) File.Delete(file);
            return file;
        }

        private static IEnumerable<Solid> Solids(GeoObjectList list)
        {
            foreach (IGeoObject go in list)
            {
                if (go is Solid s) yield return s;
                else if (go is Block b) foreach (Solid bs in Solids(b.Children)) yield return bs;
            }
        }

        /// <summary>
        /// The approximation of a <see cref="HelicalSurface"/> over the bounds of a face has the uv system of the surface, the
        /// requested precision and the same orientation.
        /// </summary>
        [TestMethod]
        public void the_approximation_has_the_same_uv_system_and_the_requested_precision()
        {
            Solid solid = HelicalSolid();
            Face face = solid.Shells[0].Faces.First(f => f.Surface is HelicalSurface);
            BoundingRect bounds = face.Area.GetExtent();
            NurbsSurface ns = face.Surface.Approximate(bounds.Left, bounds.Right, bounds.Bottom, bounds.Top, 1e-6);
            Assert.IsNotNull(ns);
            Random rnd = new Random(17);
            for (int i = 0; i < 500; i++)
            {
                GeoPoint2D uv = new GeoPoint2D(bounds.Left + rnd.NextDouble() * bounds.Width, bounds.Bottom + rnd.NextDouble() * bounds.Height);
                Assert.AreEqual(0.0, ns.PointAt(uv) | face.Surface.PointAt(uv), 2e-6, $"at {uv}");
            }
            GeoPoint2D mid = bounds.GetCenter();
            Assert.IsTrue(ns.GetNormal(mid).Normalized * face.Surface.GetNormal(mid).Normalized > 0.999, "same orientation");
        }

        /// <summary>
        /// The screw thread is exported (it threw a NullReferenceException) and imported again as a solid with the same volume.
        /// </summary>
        [TestMethod]
        public void a_helical_solid_is_exported_and_imported_again()
        {
            Solid solid = HelicalSolid();
            double volume = solid.Volume(1e-4);
            Assert.IsTrue(volume > 0.0, "the volume of the original");
            Project pr = Project.CreateSimpleProject();
            pr.GetActiveModel().Add(solid);
            string file = TempFile("helical_solid");
            new ExportStep().WriteToFile(file, pr);
            string text = File.ReadAllText(file);
            StringAssert.Contains(text, "B_SPLINE_SURFACE_WITH_KNOTS", "the helical surfaces are written as NURBS surfaces");

            ImportStep import = new ImportStep();
            GeoObjectList imported = import.Read(file);
            Solid reimported = Solids(imported).Single();
            Assert.AreEqual(volume, reimported.Volume(1e-4), volume * 1e-3, "the volume of the imported solid");
            BoundingBox e0 = solid.GetExtent(0.0), e1 = reimported.GetExtent(0.0);
            double[] a = { e0.Xmin, e0.Ymin, e0.Zmin, e0.Xmax, e0.Ymax, e0.Zmax };
            double[] b = { e1.Xmin, e1.Ymin, e1.Zmin, e1.Xmax, e1.Ymax, e1.Zmax };
            for (int i = 0; i < 6; i++) Assert.AreEqual(a[i], b[i], 1e-2, $"the extent, value {i}");
        }

        /// <summary>
        /// The name of a solid with an apostrophe and an umlaut is written as an escaped STEP string, which keeps the file
        /// readable, and comes back unchanged.
        /// </summary>
        [TestMethod]
        public void names_are_escaped_in_the_export_and_decoded_in_the_import()
        {
            const string name = "it's a Grundk\u00f6rper";
            Solid box = Make3D.MakeBox(GeoPoint.Origin, 10 * GeoVector.XAxis, 20 * GeoVector.YAxis, 40 * GeoVector.ZAxis);
            box.Name = name;
            Project pr = Project.CreateSimpleProject();
            pr.GetActiveModel().Add(box);
            string file = TempFile("escaped_name");
            new ExportStep().WriteToFile(file, pr);
            string text = File.ReadAllText(file);
            StringAssert.Contains(text, "MANIFOLD_SOLID_BREP('it''s a Grundk\\X2\\00F6\\X0\\rper'", "the escaped name");
            Assert.IsFalse(text.Contains(name), "no raw name in the file");

            ImportStep import = new ImportStep();
            GeoObjectList imported = import.Read(file);
            Solid reimported = Solids(imported).Single();
            Assert.AreEqual(name, reimported.Name);
            BoundingBox ext = reimported.GetExtent(0.0);
            Assert.AreEqual(10.0, ext.Xmax, 1e-6);
            Assert.AreEqual(40.0, ext.Zmax, 1e-6);
        }

        [TestMethod]
        public void step_strings_are_decoded()
        {
            Assert.AreEqual("it's", ImportStep.DecodeString("it''s"));
            Assert.AreEqual("a\\b", ImportStep.DecodeString("a\\\\b"));
            Assert.AreEqual("Volumenk\u00f6rper1", ImportStep.DecodeString("Volumenk\\X\\F6rper1"));
            Assert.AreEqual("Grundk\u00f6rper", ImportStep.DecodeString("Grundk\\X2\\00F6\\X0\\rper"));
            Assert.AreEqual("\u00c4\u00d6", ImportStep.DecodeString("\\X2\\00C400D6\\X0\\"));
            Assert.AreEqual("\U0001F600", ImportStep.DecodeString("\\X4\\0001F600\\X0\\"));
            Assert.AreEqual("\u00e9", ImportStep.DecodeString("\\S\\i"));
            Assert.AreEqual("C:\\temp", ImportStep.DecodeString("C:\\temp"), "a single backslash is kept");
            foreach (string s in new[] { "", "plain", "it's", "a\\b", "Grundk\u00f6rper", "\u00c4\u00d6 \U0001F600 x", "'\\'" })
            {
                string literal = ExportStep.StepString(s);
                Assert.IsTrue(literal.StartsWith("'") && literal.EndsWith("'"), "quoted");
                Assert.AreEqual(s, ImportStep.DecodeString(literal.Substring(1, literal.Length - 2)), $"round trip of {s}");
            }
        }

        private static SweptCircleSurface WavyPipe()
        {
            GeoPoint[] points = new GeoPoint[7];
            for (int i = 0; i < points.Length; i++) points[i] = new GeoPoint(3.0 * i, 2.0 * System.Math.Sin(0.9 * i), 1.0);
            BSpline spine = BSpline.Construct();
            spine.ThroughPoints(points, 3, false);
            return new SweptCircleSurface(spine, 1.0);
        }

        [TestMethod]
        public void the_approximation_of_a_swept_circle_surface_has_the_same_uv_system_and_the_requested_precision()
        {
            SweptCircleSurface pipe = WavyPipe();
            BoundingRect domain = new BoundingRect(0.1, 0.0, 0.9, 2.0 * System.Math.PI);
            NurbsSurface ns = pipe.Approximate(domain.Left, domain.Right, domain.Bottom, domain.Top, 1e-6);
            Assert.IsNotNull(ns);
            System.Random rnd = new System.Random(17);
            for (int i = 0; i < 500; i++)
            {
                GeoPoint2D uv = new GeoPoint2D(domain.Left + rnd.NextDouble() * domain.Width, domain.Bottom + rnd.NextDouble() * domain.Height);
                Assert.AreEqual(0.0, ns.PointAt(uv) | pipe.PointAt(uv), 2e-6, $"at {uv}");
            }
            // the same orientation
            GeoPoint2D mid = domain.GetCenter();
            Assert.IsTrue(ns.GetNormal(mid).Normalized * pipe.GetNormal(mid).Normalized > 0.999, "same orientation");
        }

        /// <summary>
        /// Faces on the pipe are exported as ADVANCED_FACEs on NURBS surfaces, also when they cross v=0, the seam of the
        /// pipe, or span more than pi.
        /// </summary>
        [TestMethod]
        public void faces_on_a_pipe_are_exported_with_nurbs_surfaces()
        {
            foreach (BoundingRect domain in new[] { new BoundingRect(0.1, 0.5, 0.9, 2.5), new BoundingRect(0.1, -1.0, 0.9, 4.0) })
            {
                Face face = Face.MakeFace(WavyPipe(), domain);
                Assert.IsNotNull(face);
                Project pr = Project.CreateSimpleProject();
                pr.GetActiveModel().Add(face);
                string step = System.Text.Encoding.UTF8.GetString(new ExportStep().WriteToByteArray(pr));
                string name = $"{domain.Bottom}..{domain.Top}";
                Assert.IsTrue(step.Contains("ADVANCED_FACE"), $"a face for {name}");
                Assert.IsTrue(step.Contains("B_SPLINE_SURFACE_WITH_KNOTS"), $"the pipe is exported as a NURBS surface for {name}");
            }
        }

        /// <summary>
        /// The flank of a thread with many turns needs more than 400 intervals along the helix. The refinement used to stop
        /// there, more than 4e-3 off for 50 turns (ported from ShapeIt 8826579).
        /// </summary>
        [TestMethod]
        [DataRow(15)]
        [DataRow(50)]
        public void the_approximation_of_a_long_thread_has_the_requested_precision(int turns)
        {
            Axis axis = new Axis(GeoPoint.Origin, GeoVector.ZAxis);
            HelicalSweepSurface flank = new HelicalSweepSurface(Line.TwoPoints(new GeoPoint(4, 0, 0), new GeoPoint(5, 0, 0.6)), 1.5, axis);
            double vmax = turns * 2.0 * Math.PI;
            NurbsSurface ns = flank.Approximate(0.0, 1.0, 0.0, vmax, 1e-6);
            Assert.IsNotNull(ns);
            Random rnd = new Random(17);
            for (int i = 0; i < 2000; i++)
            {
                GeoPoint2D uv = new GeoPoint2D(rnd.NextDouble(), rnd.NextDouble() * vmax);
                Assert.AreEqual(0.0, ns.PointAt(uv) | flank.PointAt(uv), 2e-6, $"at {uv}");
            }
        }

        /// <summary>
        /// A thread with 15 turns must survive the export to and the import from STEP. The edges are exported precisely,
        /// so the surfaces of the flanks have to be precise as well (they were 1.5e-5 off).
        /// </summary>
        [TestMethod]
        [DataRow(1.5)]
        [DataRow(-1.5)]
        public void a_long_thread_is_consistent_after_the_step_round_trip(double pitch)
        {
            Plane plane = new Plane(GeoPoint.Origin, GeoVector.XAxis, GeoVector.ZAxis);
            Polyline2D profile = new Polyline2D([new GeoPoint2D(4, 0), new GeoPoint2D(5, 0.5), new GeoPoint2D(5, 0.7), new GeoPoint2D(4, 1.2), new GeoPoint2D(4, 0)]);
            Face face = Face.MakeFace(new PlaneSurface(plane), new SimpleShape(new Border(profile)));
            Shell shell = Make3D.MakeHelicalSolid(face, new Axis(GeoPoint.Origin, GeoVector.ZAxis), pitch, 22.5, 0.0, true);
            Assert.IsNotNull(shell);
            // the flanks consist of half turns, a boolean operation would also combine them to long faces
            shell.CombineConnectedFaces();
            HelicalSweepSurface[] flanks = shell.Faces.Select(f => f.Surface).OfType<HelicalSweepSurface>().ToArray();
            Assert.AreEqual(2, flanks.Length, "one face for each flank");
            Solid thread = Solid.MakeSolid(shell);
            double volume = thread.Volume(0.001);
            Project pr = Project.CreateSimpleProject();
            pr.GetActiveModel().Add(thread);
            string file = TempFile($"long_thread_{pitch}");
            try
            {
                new ExportStep().WriteToFile(file, pr);
                GeoObjectList imported = new ImportStep().Read(file);
                Assert.AreEqual(1, imported.Count);
                Solid solid = imported[0] as Solid;
                Assert.IsNotNull(solid);
                Assert.AreEqual(0, solid.Shells[0].OpenEdges.Length, "closed");
                Assert.IsTrue(solid.Shells[0].CheckConsistency(), "consistent");
                Assert.AreEqual(volume, solid.Volume(0.001), 1e-4 * volume);
                foreach (NurbsSurface ns in solid.Shells[0].Faces.Select(f => f.Surface).OfType<NurbsSurface>())
                {
                    ns.GetNaturalBounds(out double umin, out double umax, out double vmin, out double vmax);
                    for (int i = 0; i <= 500; i++)
                    {
                        GeoPoint p = ns.PointAt(new GeoPoint2D((umin + umax) / 2.0, vmin + i * (vmax - vmin) / 500));
                        double distance = flanks.Min(s => s.PointAt(s.PositionOf(p)) | p);
                        Assert.AreEqual(0.0, distance, 1e-5, $"the flank at {p}");
                    }
                }
            }
            finally
            {
                File.Delete(file);
            }
        }
    }
}
