using CADability.GeoObject;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Path = System.IO.Path;

namespace CADability.Tests
{
    /// <summary>
    /// A face which goes all the way around a closed B-spline surface in a STEP file, e.g. the face made by
    /// <see cref="Face.MakeFace(ISurface, BoundingRect)"/> on a <see cref="RuledSurface"/> between two full circles.
    /// <list type="bullet">
    /// <item><see cref="ExportStep"/> wrote <c>u_closed</c> = <c>.F.</c> for a closed surface which is not flagged as
    /// periodic (the surface written for a ruled surface, the approximation of a surface without a STEP entity).</item>
    /// <item><see cref="ImportStep"/> relied on this flag, which is for information only: with <c>.F.</c> the surface was
    /// not periodic, the two bounds of the face which remain without the seam were open lines without area in the
    /// parameter space, and the face was dropped ("face not imported"). Only where the surface was recognized as a cone
    /// or cylinder the face was read.</item>
    /// </list>
    /// </summary>
    [TestClass]
    public class StepClosedNurbsFaceTests
    {
        private static string StepFile(string name, [CallerFilePath] string thisFile = "")
            => Path.Combine(Path.GetDirectoryName(thisFile)!, "Files", "Step", name);

        private static string TempFile(string name)
        {
            string dir = Path.Combine(Path.GetTempPath(), "CADabilityTests");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, name + "_" + Guid.NewGuid().ToString("N") + ".stp");
            return file;
        }

        private static Ellipse Circle(double radius, GeoPoint center, GeoVector dirx, GeoVector diry, double sweep = 2 * Math.PI)
        {
            Ellipse e = Ellipse.Construct();
            Plane plane = new Plane(center, dirx, diry);
            if (sweep >= 2 * Math.PI) e.SetCirclePlaneCenterRadius(plane, center, radius);
            else e.SetArcPlaneCenterRadiusAngles(plane, center, radius, 0.0, sweep);
            return e;
        }

        /// <summary>
        /// Ruled surfaces between a circle of radius 50 at z = 0 and a circle of radius 30 at z = 20. Only "coaxial" is a
        /// cone, which the import recognizes; the others stay B-spline surfaces.
        /// </summary>
        private static RuledSurface Ruled(string name, double sweep = 2 * Math.PI)
        {
            GeoVector x = GeoVector.XAxis, y = GeoVector.YAxis;
            Ellipse first = Circle(50, GeoPoint.Origin, x, y, sweep);
            switch (name)
            {
                case "coaxial": return new RuledSurface(first, Circle(30, new GeoPoint(0, 0, 20), x, y, sweep));
                case "shifted": return new RuledSurface(first, Circle(30, new GeoPoint(10, 0, 20), x, y, sweep)); // an oblique cone
                case "rotated": return new RuledSurface(first, Circle(30, new GeoPoint(0, 0, 20), y, -x, sweep)); // a hyperboloid
                case "tilted": return new RuledSurface(first, Circle(30, new GeoPoint(0, 0, 20), x, new GeoVector(0, 1, 0.3).Normalized, sweep));
                default: throw new ArgumentException(name);
            }
        }

        private static List<Face> Faces(GeoObjectList list)
        {
            List<Face> faces = new List<Face>();
            void Collect(IGeoObject go)
            {
                if (go is Face f) faces.Add(f);
                else if (go is Shell sh) faces.AddRange(sh.Faces);
                else if (go is Solid so) foreach (Shell s in so.Shells) faces.AddRange(s.Faces);
                else if (go is Block b) foreach (IGeoObject c in b.Children) Collect(c);
            }
            foreach (IGeoObject go in list) Collect(go);
            return faces;
        }

        private static string Export(IGeoObject go, string name)
        {
            Project project = Project.CreateSimpleProject();
            project.GetActiveModel().Add(go);
            string file = TempFile(name);
            new ExportStep().WriteToFile(file, project);
            return file;
        }

        private static List<Face> Import(string file)
        {
            ImportStep import = new ImportStep();
            GeoObjectList read = import.Read(file);
            Assert.AreEqual(0, import.Problems.Count, "import problems: " + string.Join("; ", import.Problems.Select(p => $"#{p.Key} {p.Value}")));
            return Faces(read);
        }

        /// <summary>
        /// Each point of <paramref name="ruled"/> inside 0..1 x 0..1 is on exactly one of the faces: together they are the
        /// face that was written, neither less nor more. The points avoid the lines where the import may split the face.
        /// </summary>
        private static void AssertFacesCover(RuledSurface ruled, List<Face> faces)
        {
            Assert.IsTrue(faces.Count > 0, "no face read");
            foreach (Face face in faces) Assert.IsTrue(face.CheckConsistency(), "consistent face");
            for (int i = 0; i < 40; i++)
            {
                for (int j = 1; j < 6; j++)
                {
                    GeoPoint2D uv = new GeoPoint2D((i + 0.37) / 40.0, j / 6.0);
                    GeoPoint p = ruled.PointAt(uv);
                    int found = 0;
                    foreach (Face face in faces)
                    {
                        GeoPoint2D pos = face.Surface.PositionOf(p);
                        if ((face.Surface.PointAt(pos) | p) < 1e-5 && face.Contains(ref pos, false)) ++found;
                    }
                    Assert.AreEqual(1, found, $"faces which contain the point at {uv} of the ruled surface");
                }
            }
        }

        /// <summary>The <c>u_closed</c> and <c>v_closed</c> of the only B-spline surface in <paramref name="file"/>.</summary>
        private static (string u, string v) ClosedFlags(string file)
        {
            string text = File.ReadAllText(file);
            MatchCollection m = Regex.Matches(text, @"B_SPLINE_SURFACE(?:_WITH_KNOTS)?\s*\((?:\s*'[^']*'\s*,)?\s*\d+\s*,\s*\d+\s*,\s*\(.*?\)\s*\)\s*,\s*\.\w+\.\s*,\s*(\.\w\.)\s*,\s*(\.\w\.)\s*,\s*\.\w\.", RegexOptions.Singleline);
            Assert.AreEqual(1, m.Count, "one B-spline surface in the file");
            return (m[0].Groups[1].Value, m[0].Groups[2].Value);
        }

        /// <summary>
        /// The reproduction: a face on the ruled surface between two full circles is written and read again. Except for
        /// "coaxial" no face was read.
        /// </summary>
        [TestMethod]
        [DataRow("coaxial")]
        [DataRow("shifted")]
        [DataRow("rotated")]
        [DataRow("tilted")]
        public void a_face_between_two_full_circles_survives_the_step_round_trip(string name)
        {
            RuledSurface ruled = Ruled(name);
            string file = Export(Face.MakeFace(ruled, new BoundingRect(0, 0, 1, 1)), "ruled-circles-" + name);
            try
            {
                AssertFacesCover(ruled, Import(file));
            }
            finally
            {
                File.Delete(file);
            }
        }

        /// <summary>The surface between two full circles is written as closed in u, the one between two arcs is not.</summary>
        [TestMethod]
        [DataRow("shifted", 2 * Math.PI, ".T.")]
        [DataRow("rotated", 2 * Math.PI, ".T.")]
        [DataRow("shifted", Math.PI, ".F.")]
        [DataRow("shifted", 1.0, ".F.")]
        public void the_export_tells_whether_the_surface_is_closed(string name, double sweep, string uClosed)
        {
            string file = Export(Face.MakeFace(Ruled(name, sweep), new BoundingRect(0, 0, 1, 1)), "ruled-closed-flag-" + name);
            try
            {
                (string u, string v) = ClosedFlags(file);
                Assert.AreEqual(uClosed, u, "u_closed");
                Assert.AreEqual(".F.", v, "v_closed");
            }
            finally
            {
                File.Delete(file);
            }
        }

        /// <summary>
        /// The flags are for information only and of the type LOGICAL: a file which says <c>.F.</c> or <c>.U.</c> for the
        /// closed surface (as CADability wrote it) is read as well.
        /// </summary>
        [TestMethod]
        [DataRow("shifted", ".F.")]
        [DataRow("shifted", ".U.")]
        [DataRow("rotated", ".F.")]
        [DataRow("tilted", ".F.")]
        public void a_closed_surface_which_is_not_flagged_as_closed_is_read(string name, string flag)
        {
            RuledSurface ruled = Ruled(name);
            string file = Export(Face.MakeFace(ruled, new BoundingRect(0, 0, 1, 1)), "ruled-not-flagged-" + name);
            try
            {
                string text = File.ReadAllText(file);
                string changed = text.Replace(".UNSPECIFIED.,.T.,.F.,.F.)B_SPLINE_SURFACE_WITH_KNOTS", ".UNSPECIFIED.," + flag + ",.F.,.F.)B_SPLINE_SURFACE_WITH_KNOTS");
                Assert.AreNotEqual(text, changed, "fixture: the flag was replaced");
                File.WriteAllText(file, changed);
                AssertFacesCover(ruled, Import(file));
            }
            finally
            {
                File.Delete(file);
            }
        }

        /// <summary>
        /// The same face as other systems write it: one vertex for each circle and a single seam edge, which the loop uses
        /// in both directions, on a closed surface with <c>u_closed</c> = <c>.F.</c>.
        /// </summary>
        [TestMethod]
        public void a_face_with_a_seam_on_a_closed_surface_which_is_not_flagged_as_closed_is_read()
        {
            AssertFacesCover(Ruled("shifted"), Import(StepFile("closed_bspline_face_seam.stp")));
        }

        /// <summary>Faces between two arcs which are not closed were read before and still are, as a single face.</summary>
        [TestMethod]
        [DataRow("coaxial", Math.PI)]
        [DataRow("shifted", Math.PI)]
        [DataRow("rotated", 1.0)]
        [DataRow("tilted", 5.0)]
        public void a_face_between_two_arcs_survives_the_step_round_trip(string name, double sweep)
        {
            RuledSurface ruled = Ruled(name, sweep);
            string file = Export(Face.MakeFace(ruled, new BoundingRect(0, 0, 1, 1)), "ruled-arcs-" + name);
            try
            {
                List<Face> faces = Import(file);
                Assert.AreEqual(1, faces.Count, "one face read");
                AssertFacesCover(ruled, faces);
            }
            finally
            {
                File.Delete(file);
            }
        }

        /// <summary>
        /// <see cref="Make3D.MakeRuledShell"/> between the two coaxial circles makes two half cones, which are written as
        /// conical surfaces: nothing changed for them.
        /// </summary>
        [TestMethod]
        public void the_ruled_shell_between_two_full_circles_survives_the_step_round_trip()
        {
            GeoObject.Path first = GeoObject.Path.Construct(), second = GeoObject.Path.Construct();
            first.Set(new ICurve[] { Circle(50, GeoPoint.Origin, GeoVector.XAxis, GeoVector.YAxis) });
            second.Set(new ICurve[] { Circle(30, new GeoPoint(0, 0, 20), GeoVector.XAxis, GeoVector.YAxis) });
            Shell shell = Make3D.MakeRuledShell(first, second, Project.CreateSimpleProject()) as Shell;
            Assert.IsNotNull(shell, "fixture: a shell");
            string file = Export(shell, "ruled-shell-circles");
            try
            {
                List<Face> faces = Import(file);
                Assert.AreEqual(shell.Faces.Length, faces.Count, "faces read");
                AssertFacesCover(Ruled("coaxial"), faces);
            }
            finally
            {
                File.Delete(file);
            }
        }
    }
}
