using CADability.GeoObject;
using System.Globalization;
using System.Text.RegularExpressions;
using Path = System.IO.Path;

namespace CADability.Tests
{
    /// <summary>
    /// A face which goes all the way around a periodic surface, as <see cref="Face.MakeFace(ISurface, BoundingRect)"/> makes
    /// it, has no seam edge: where it meets itself there are two edges on the same curve and two vertices in the same point
    /// at each end. CADability has no faces with a seam edge (<see cref="Face.Area"/> and <see cref="Face.Clone()"/> do
    /// not work with one), so the face stays as it is, but <see cref="ExportStep"/> wrote it like that: two
    /// <c>VERTEX_POINT</c>s 1e-14 apart and two <c>EDGE_CURVE</c>s on the same line, which is a slit for a reader that does
    /// not merge by position. Now the file has a seam as STEP expects it, one <c>EDGE_CURVE</c> used in both directions.
    /// <see cref="ImportStep"/> did not read a face bounded by nothing but its seams, the whole sphere or torus.
    /// </summary>
    [TestClass]
    public class MakeFaceSeamTests
    {
        private static Ellipse Circle(double radius, GeoPoint center, GeoVector dirx, GeoVector diry)
        {
            Ellipse e = Ellipse.Construct();
            e.SetCirclePlaneCenterRadius(new Plane(center, dirx, diry), center, radius);
            return e;
        }

        private static ISurface Surface(string name)
        {
            GeoVector x = GeoVector.XAxis, y = GeoVector.YAxis, z = GeoVector.ZAxis;
            switch (name)
            {
                case "cylinder": return new CylindricalSurface(GeoPoint.Origin, 10 * x, 10 * y, z);
                case "cone": return new ConicalSurface(GeoPoint.Origin, x, y, z, Math.PI / 6);
                case "torus": return new ToroidalSurface(GeoPoint.Origin, x, y, z, 20, 5);
                case "sphere": return new SphericalSurface(GeoPoint.Origin, 10 * x, 10 * y, 10 * z);
                // an oblique cone, a hyperboloid and one between tilted circles: they stay B-spline surfaces in the file
                case "shifted": return new RuledSurface(Circle(50, GeoPoint.Origin, x, y), Circle(30, new GeoPoint(10, 0, 20), x, y));
                case "rotated": return new RuledSurface(Circle(50, GeoPoint.Origin, x, y), Circle(30, new GeoPoint(0, 0, 20), y, -x));
                case "tilted": return new RuledSurface(Circle(50, GeoPoint.Origin, x, y), Circle(30, new GeoPoint(0, 0, 20), x, new GeoVector(0, 1, 0.3).Normalized));
                default: throw new ArgumentException(name);
            }
        }

        /// <summary>The whole period of the surface, and the whole surface where it is closed.</summary>
        private static BoundingRect Whole(string name)
        {
            switch (name)
            {
                case "cylinder": return new BoundingRect(0, 0, 2 * Math.PI, 20);
                case "cone": return new BoundingRect(0, 5, 2 * Math.PI, 20);
                case "torus": return new BoundingRect(0, 0, 2 * Math.PI, 2 * Math.PI);
                case "sphere": return new BoundingRect(0, -Math.PI / 2, 2 * Math.PI, Math.PI / 2);
                default: return new BoundingRect(0, 0, 1, 1);
            }
        }

        private static string Export(IGeoObject go, string name)
        {
            Project project = Project.CreateSimpleProject();
            project.GetActiveModel().Add(go);
            string dir = Path.Combine(Path.GetTempPath(), "CADabilityTests");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, name + "_" + Guid.NewGuid().ToString("N") + ".stp");
            new ExportStep().WriteToFile(file, project);
            return file;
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

        private static GeoObjectList Import(string file)
        {
            ImportStep import = new ImportStep();
            GeoObjectList read = import.Read(file);
            Assert.AreEqual(0, import.Problems.Count, "import problems: " + string.Join("; ", import.Problems.Select(p => $"#{p.Key} {p.Value}")));
            return read;
        }

        /// <summary>The topology of a STEP file, as far as the tests look at it.</summary>
        private sealed class StepTopology
        {
            public readonly List<GeoPoint> VertexPoints = new List<GeoPoint>();
            public readonly Dictionary<int, List<bool>> UsesOfEdgeCurve = new Dictionary<int, List<bool>>(); // the orientations
            public readonly string Text;

            public StepTopology(string file)
            {
                Text = File.ReadAllText(file);
                Dictionary<int, GeoPoint> points = new Dictionary<int, GeoPoint>();
                foreach (Match m in Regex.Matches(Text, @"#(\d+)\s*=\s*CARTESIAN_POINT\s*\(\s*'[^']*'\s*,\s*\(([^)]*)\)"))
                {
                    double[] c = m.Groups[2].Value.Split(',').Select(v => double.Parse(v.Trim(), CultureInfo.InvariantCulture)).ToArray();
                    if (c.Length == 3) points[int.Parse(m.Groups[1].Value)] = new GeoPoint(c[0], c[1], c[2]);
                }
                foreach (Match m in Regex.Matches(Text, @"VERTEX_POINT\s*\(\s*'[^']*'\s*,\s*#(\d+)\s*\)")) VertexPoints.Add(points[int.Parse(m.Groups[1].Value)]);
                foreach (Match m in Regex.Matches(Text, @"#(\d+)\s*=\s*EDGE_CURVE\s*\(")) UsesOfEdgeCurve[int.Parse(m.Groups[1].Value)] = new List<bool>();
                foreach (Match m in Regex.Matches(Text, @"ORIENTED_EDGE\s*\(\s*'[^']*'\s*,\s*\*\s*,\s*\*\s*,\s*#(\d+)\s*,\s*\.([TF])\.\s*\)"))
                {
                    UsesOfEdgeCurve[int.Parse(m.Groups[1].Value)].Add(m.Groups[2].Value == "T");
                }
            }

            public int Seams => UsesOfEdgeCurve.Values.Count(uses => uses.Count == 2);

            public void AssertNoCoincidentVertices()
            {
                for (int i = 0; i < VertexPoints.Count; i++)
                {
                    for (int j = i + 1; j < VertexPoints.Count; j++)
                    {
                        Assert.IsTrue((VertexPoints[i] | VertexPoints[j]) > 1e-6, $"two VERTEX_POINTs at {VertexPoints[i]}");
                    }
                }
                foreach (List<bool> uses in UsesOfEdgeCurve.Values)
                {
                    Assert.IsTrue(uses.Count == 1 || (uses.Count == 2 && uses[0] != uses[1]), "an EDGE_CURVE is used once, or as a seam once in each direction");
                }
            }
        }

        /// <summary>
        /// Each point of <paramref name="surface"/> inside <paramref name="domain"/> is on exactly one of the faces: together
        /// they are the face that was written. The points avoid the lines where the import may split the face.
        /// </summary>
        private static void AssertFacesCover(ISurface surface, BoundingRect domain, List<Face> faces)
        {
            Assert.IsTrue(faces.Count > 0, "no face read");
            foreach (Face face in faces) Assert.IsTrue(face.CheckConsistency(), "consistent face");
            for (int i = 0; i < 40; i++)
            {
                for (int j = 1; j < 7; j++)
                {
                    GeoPoint2D uv = new GeoPoint2D(domain.Left + domain.Width * (i + 0.37) / 40.0, domain.Bottom + domain.Height * (j - 0.37) / 6.0);
                    GeoPoint p = surface.PointAt(uv);
                    int found = 0;
                    foreach (Face face in faces)
                    {
                        GeoPoint2D pos = face.Surface.PositionOf(p);
                        if ((face.Surface.PointAt(pos) | p) < 1e-5 && face.Contains(ref pos, false)) ++found;
                    }
                    Assert.AreEqual(1, found, $"faces which contain the point at {uv} of the surface");
                }
            }
        }

        /// <summary>
        /// The reproduction: the face all the way around is written with one vertex at each end of the seam and one edge
        /// curve for the seam. It was four vertices and four edge curves (two and two for the sphere, whose vertices are
        /// the poles).
        /// </summary>
        [TestMethod]
        [DataRow("cylinder", 2, 3, 1)]
        [DataRow("cone", 2, 3, 1)]
        [DataRow("shifted", 2, 3, 1)]
        [DataRow("rotated", 2, 3, 1)]
        [DataRow("torus", 1, 2, 2)]
        [DataRow("sphere", 2, 1, 1)]
        public void a_face_all_the_way_around_is_written_with_a_seam(string name, int vertices, int edgeCurves, int seams)
        {
            string file = Export(Face.MakeFace(Surface(name), Whole(name)), "seam-" + name);
            try
            {
                StepTopology step = new StepTopology(file);
                step.AssertNoCoincidentVertices();
                Assert.AreEqual(vertices, step.VertexPoints.Count, "VERTEX_POINT");
                Assert.AreEqual(edgeCurves, step.UsesOfEdgeCurve.Count, "EDGE_CURVE");
                Assert.AreEqual(seams, step.Seams, "EDGE_CURVEs used in both directions");
            }
            finally
            {
                File.Delete(file);
            }
        }

        /// <summary>The face itself is not changed by the export: it still has its four edges.</summary>
        [TestMethod]
        public void the_face_keeps_its_edges()
        {
            Face face = Face.MakeFace(Surface("cylinder"), Whole("cylinder"));
            string file = Export(face, "seam-unchanged");
            File.Delete(file);
            Assert.AreEqual(4, face.OutlineEdges.Distinct().Count(), "edges");
            Assert.AreEqual(4, face.Vertices.Length, "vertices");
            Assert.IsTrue(face.OutlineEdges.All(edge => edge.SecondaryFace == null), "no edge was connected");
            Assert.IsTrue(face.CheckConsistency(), "consistent");
        }

        /// <summary>A face over a part of the period has no seam and is written with its four vertices and edges.</summary>
        [TestMethod]
        [DataRow("cylinder", 0.5)]
        [DataRow("cylinder", 0.999)]
        [DataRow("torus", 0.5)]
        [DataRow("shifted", 0.75)]
        public void a_face_over_a_part_of_the_period_has_no_seam(string name, double part)
        {
            BoundingRect whole = Whole(name);
            BoundingRect domain = new BoundingRect(whole.Left, whole.Bottom, whole.Left + part * whole.Width, whole.Bottom + part * whole.Height);
            string file = Export(Face.MakeFace(Surface(name), domain), "no-seam-" + name);
            try
            {
                StepTopology step = new StepTopology(file);
                step.AssertNoCoincidentVertices();
                Assert.AreEqual(4, step.VertexPoints.Count, "VERTEX_POINT");
                Assert.AreEqual(4, step.UsesOfEdgeCurve.Count, "EDGE_CURVE");
                Assert.AreEqual(0, step.Seams, "EDGE_CURVEs used in both directions");
            }
            finally
            {
                File.Delete(file);
            }
        }

        /// <summary>
        /// The file with the seam is read again as the face that was written. The whole sphere and the whole torus, which
        /// are bounded by nothing but their seams, were "face not imported", also before the seam was written as one.
        /// </summary>
        [TestMethod]
        [DataRow("cylinder")]
        [DataRow("cone")]
        [DataRow("shifted")]
        [DataRow("rotated")]
        [DataRow("tilted")]
        [DataRow("torus")]
        [DataRow("sphere")]
        public void the_face_with_the_seam_survives_the_round_trip(string name)
        {
            ISurface surface = Surface(name);
            string file = Export(Face.MakeFace(surface, Whole(name)), "seam-round-trip-" + name);
            try
            {
                AssertFacesCover(Surface(name), Whole(name), Faces(Import(file)));
            }
            finally
            {
                File.Delete(file);
            }
        }

        /// <summary>
        /// The whole sphere and the whole torus make a closed shell, when they are read: the faces they are split into
        /// are connected.
        /// </summary>
        [TestMethod]
        [DataRow("torus", 2 * Math.PI * Math.PI * 20 * 5 * 5)]
        [DataRow("sphere", 4.0 / 3.0 * Math.PI * 1000)]
        public void a_closed_surface_bounded_by_its_seams_is_read_as_a_closed_shell(string name, double volume)
        {
            string file = Export(Face.MakeFace(Surface(name), Whole(name)), "seam-closed-" + name);
            try
            {
                StringAssert.Contains(File.ReadAllText(file), "CLOSED_SHELL");
                GeoObjectList read = Import(file);
                Assert.AreEqual(1, read.Count, "objects read");
                Shell? shell = read[0] as Shell ?? (read[0] as Solid)?.Shells[0];
                Assert.IsNotNull(shell, "a shell or a solid");
                Assert.IsFalse(shell.HasOpenEdgesExceptPoles(), "closed");
                Assert.AreEqual(volume, Math.Abs(shell.Volume(0.001)), volume * 1e-3, "volume");
            }
            finally
            {
                File.Delete(file);
            }
        }

        /// <summary>
        /// The import splits the face at the seam and half a period away from it; each half has the whole surface, with
        /// its own half as <see cref="ISurface.Domain"/>. A surface answers <see cref="ISurface.PositionOf"/> for its
        /// domain: the half which contains a point finds it exactly, also right at the seam. On the other half the
        /// result is the projection of a point outside of the domain: an estimate from the bounds (0.03 to 0.3 off), or a
        /// foot point inside of that half (19 off across the waist of the hyperboloid), which may even lie inside the
        /// face. So a position counts only where the surface is at the point, and then exactly one half has it.
        /// </summary>
        [TestMethod]
        [DataRow("shifted")]
        [DataRow("rotated")]
        [DataRow("tilted")]
        public void a_point_is_found_on_the_half_which_contains_it_and_only_there(string name)
        {
            ISurface surface = Surface(name);
            string file = Export(Face.MakeFace(surface, Whole(name)), "seam-position-" + name);
            try
            {
                List<Face> faces = Faces(Import(file));
                Assert.AreEqual(2, faces.Count, "fixture: two halves");
                foreach (double u in new double[] { 0.001, 0.009, 0.05, 0.2, 0.3, 0.45, 0.491, 0.509, 0.6, 0.8, 0.95, 0.991, 0.999 })
                {
                    for (int j = 1; j < 10; j++)
                    {
                        GeoPoint p = surface.PointAt(new GeoPoint2D(u, j / 10.0));
                        int found = 0;
                        foreach (Face face in faces)
                        {
                            GeoPoint2D pos = face.Surface.PositionOf(p);
                            if ((face.Surface.PointAt(pos) | p) < 1e-6 && face.Contains(ref pos, false)) ++found;
                        }
                        Assert.AreEqual(1, found, $"halves which have the point at u = {u}, v = {j / 10.0}");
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
