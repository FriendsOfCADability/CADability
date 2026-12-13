using System.Runtime.CompilerServices;
using System.Text.Json;
using CADability.Curve2D;
using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// Files stay exchangeable within 1.x in both directions: this version reads the files of version 1.9.2 with the right
    /// geometry, and writes every class 1.9.2 knows in the format 1.9.2 reads. The files in Files/Compat192 were written by
    /// CADability 1.9.2 (commit 3f59b15) from the models built in <see cref="Models"/>; 1.9.2 itself cannot run here, so the
    /// other direction is tested by the format: the properties and the kind of their values (typed for a class 1.9.2 reads
    /// with ISerializable, plain for one it reads with IJsonSerialize) must be those 1.9.2 wrote for the same models.
    /// </summary>
    [TestClass]
    public class FileFormatCompatibilityTests
    {
        private static string CompatFile(string name, [CallerFilePath] string thisFile = "")
            => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(thisFile)!, "Files", "Compat192", name + ".cdb.json");
        private static string StepFile(string name, [CallerFilePath] string thisFile = "")
            => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(thisFile)!, "Files", "Step", name);

        private static Solid Box(double x, double y, double z, double dx, double dy, double dz)
            => Make3D.MakeBox(new GeoPoint(x, y, z), dx * GeoVector.XAxis, dy * GeoVector.YAxis, dz * GeoVector.ZAxis);
        private static Solid Cylinder(GeoPoint c, GeoVector r, GeoVector h) => Make3D.MakeCylinder(c, r, h);
        private static Solid RevolvedSpline()
        {
            BSpline b = BSpline.Construct();
            b.ThroughPoints(new[] { new GeoPoint(10, 0, 0), new GeoPoint(12, 0, 3), new GeoPoint(11, 0, 6), new GeoPoint(10, 0, 9) }, 3, false);
            GeoObject.Path path = GeoObject.Path.Construct();
            path.Set(new ICurve[] { Line.TwoPoints(new GeoPoint(0, 0, 0), new GeoPoint(10, 0, 0)), b, Line.TwoPoints(new GeoPoint(10, 0, 9), new GeoPoint(0, 0, 9)),
                Line.TwoPoints(new GeoPoint(0, 0, 9), new GeoPoint(0, 0, 0)) });
            Face f = Face.MakeFace(new GeoObjectList(path));
            return (Solid)Make3D.Rotate(f, new Axis(GeoPoint.Origin, GeoVector.ZAxis), SweepAngle.Full, 0.0, null);
        }
        private static Solid RuledSolidMinusBox()
        {
            Ellipse e = Ellipse.Construct();
            e.SetEllipseCenterAxis(GeoPoint.Origin, 5 * GeoVector.XAxis, 3 * GeoVector.YAxis);
            GeoObject.Path p1 = GeoObject.Path.Construct();
            p1.Set(new ICurve[] { e });
            GeoObject.Path p2 = GeoObject.Path.Construct();
            GeoPoint[] pp = { new GeoPoint(-4, -4, 10), new GeoPoint(4, -4, 10), new GeoPoint(4, 4, 10), new GeoPoint(-4, 4, 10) };
            p2.Set(Enumerable.Range(0, 4).Select(i => (ICurve)Line.TwoPoints(pp[i], pp[(i + 1) % 4])).ToArray());
            return Solid.Subtract(Make3D.MakeRuledSolid(p1, p2, null), Box(0, 0, 3, 10, 10, 4)).Single();
        }

        /// <summary>
        /// The models of the files in Files/Compat192, with the volume of the solid when 1.9.2 made it. The booleans of this
        /// version give the same solids, except for the ruled solid, whose volume differs a little (445.21 here).
        /// </summary>
        private static IEnumerable<(string name, Func<IGeoObject[]> make, double volume)> Models()
        {
            yield return ("crossing-cylinders", () => Solid.Subtract(Cylinder(new GeoPoint(0, 0, -10), 5 * GeoVector.XAxis, 20 * GeoVector.ZAxis),
                Cylinder(new GeoPoint(-10, 0, 0), 3 * GeoVector.ZAxis, 20 * GeoVector.XAxis)), 1301.426);
            yield return ("crossing-cylinders-unite", () => new IGeoObject[] { Solid.Unite(Cylinder(new GeoPoint(0, 0, -10), 5 * GeoVector.XAxis, 20 * GeoVector.ZAxis),
                Cylinder(new GeoPoint(-10, 1, 0), 3 * GeoVector.ZAxis, 20 * GeoVector.XAxis)) }, 1873.706);
            yield return ("sphere-minus-cylinder", () => Solid.Subtract(Make3D.MakeSphere(GeoPoint.Origin, 5),
                Cylinder(new GeoPoint(1, 0.5, -10), 2 * GeoVector.XAxis, 20 * GeoVector.ZAxis)), 406.593);
            yield return ("torus-minus-cylinder", () => Solid.Subtract(Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 10, 3),
                Cylinder(new GeoPoint(10, 0, -10), 2 * GeoVector.XAxis, 20 * GeoVector.ZAxis)), 1705.585);
            yield return ("ruled-solid-minus-box", () => new IGeoObject[] { RuledSolidMinusBox() }, 459.963);
            yield return ("revolution-bspline", () => new IGeoObject[] { RevolvedSpline() }, 3529.230);
            yield return ("step-issue153", () => new ImportStep().Read(StepFile("issue153.stp")).ToArray(), 552464.645);
        }

        private static Solid TheSolid(Project project) => project.GetActiveModel().AllObjects.OfType<Solid>().Single();

        /// <summary>
        /// The files of 1.9.2 are read with the volume 1.9.2 made. The intersection curves of crossing cylinders used to come
        /// back with 2d curves a period off (1138.44 instead of 1301.43), because their uv values were moved to where
        /// PositionOf puts them, which depends on the domain of the surface, and the file does not keep that.
        /// </summary>
        [TestMethod]
        public void the_files_of_version_1_9_2_are_read_with_their_volume()
        {
            foreach ((string name, _, double volume) in Models())
            {
                Project project = Project.ReadFromFile(CompatFile(name), "cdb");
                Assert.IsNotNull(project, name);
                Solid solid = TheSolid(project);
                Assert.AreEqual(volume, solid.Volume(1e-3), 1e-6 * volume + 1e-3, name);
                Assert.AreEqual(0, solid.Shells.Sum(s => s.OpenEdgesExceptPoles.Length), name + ": closed");
            }
        }

        /// <summary>
        /// The 2d curves of the intersection curves of a file of 1.9.2 are objects of the class 1.9.2 had,
        /// InterpolatedDualSurfaceCurve.ProjectedCurve, which is a <see cref="ProjectedCurve"/>, and they lie on the face.
        /// </summary>
        [TestMethod]
        public void the_2d_curves_of_intersections_of_version_1_9_2_fit_their_faces()
        {
            Solid solid = TheSolid(Project.ReadFromFile(CompatFile("crossing-cylinders"), "cdb"));
            int count = 0;
            foreach (Face face in solid.Shells[0].Faces)
            {
                foreach (Edge edge in face.AllEdges)
                {
                    if (!(edge.Curve3D is InterpolatedDualSurfaceCurve)) continue;
                    ICurve2D c2d = edge.Curve2D(face);
#pragma warning disable CS0618 // the class of version 1.9.2
                    Assert.IsInstanceOfType(c2d, typeof(InterpolatedDualSurfaceCurve.ProjectedCurve));
#pragma warning restore CS0618
                    Assert.IsInstanceOfType(c2d, typeof(ProjectedCurve));
                    for (int i = 0; i <= 8; i++)
                    {
                        Assert.AreEqual(0.0, edge.Curve3D.DistanceTo(face.Surface.PointAt(c2d.PointAt(i / 8.0))), 1e-6, "on the 3d curve");
                    }
                    count++;
                }
                foreach (Edge[] loop in new[] { face.OutlineEdges }.Concat(Enumerable.Range(0, face.HoleCount).Select(face.HoleEdges)))
                {
                    for (int i = 0; i < loop.Length; i++)
                    {
                        GeoPoint2D end = loop[i].Curve2D(face).EndPoint, start = loop[(i + 1) % loop.Length].Curve2D(face).StartPoint;
                        Assert.AreEqual(0.0, end | start, 1e-6, "the outline of the face is closed in uv");
                    }
                }
            }
            Assert.AreEqual(8, count, "four intersection curves, each on two faces");
        }

        /// <summary>
        /// What this version writes for the same models has, for every class that also occurs in the file of 1.9.2, at least
        /// the properties 1.9.2 wrote, with values of the same kind, and is read back with the same volume.
        /// </summary>
        [TestMethod]
        public void the_classes_of_version_1_9_2_are_written_in_its_format()
        {
            foreach ((string name, Func<IGeoObject[]> make, double volume) in Models())
            {
                IGeoObject[] made = make();
                byte[] written = WrittenInFormatOf192(name, made);
                Assert.IsFalse(System.Text.Encoding.UTF8.GetString(written).Contains("\"SurfaceOfIntersection\""), name + ": all intersection curves in the class of 1.9.2");
                Project read = Project.ReadFromJson(new MemoryStream(written));
                double before = made.OfType<Solid>().Single().Volume(1e-3);
                Assert.AreEqual(before, TheSolid(read).Volume(1e-3), 1e-6 * before + 1e-3, name + ": read back");
            }
        }

        /// <summary>
        /// Writes <paramref name="made"/> into a project and asserts that every class which also occurs in the file of 1.9.2
        /// with the same <paramref name="name"/> has at least the properties 1.9.2 wrote, with values of the same kind.
        /// Returns the file.
        /// </summary>
        private static byte[] WrittenInFormatOf192(string name, IGeoObject[] made)
        {
            Project project = Project.CreateSimpleProject();
            foreach (IGeoObject go in made) project.GetActiveModel().Add(go);
            MemoryStream stream = new MemoryStream();
            project.WriteToJson(stream);
            byte[] written = stream.ToArray();
            Dictionary<string, Dictionary<string, HashSet<string>>> expected = Shape(File.ReadAllText(CompatFile(name)));
            Dictionary<string, Dictionary<string, HashSet<string>>> actual = Shape(System.Text.Encoding.UTF8.GetString(written));
            foreach (KeyValuePair<string, Dictionary<string, HashSet<string>>> type in expected)
            {
                if (!actual.TryGetValue(type.Key, out Dictionary<string, HashSet<string>>? properties)) continue; // other geometry
                foreach (KeyValuePair<string, HashSet<string>> property in type.Value)
                {
                    Assert.IsTrue(properties.ContainsKey(property.Key), $"{name}: {type.Key} has {property.Key}");
                    Assert.IsTrue(properties[property.Key].IsSubsetOf(property.Value),
                        $"{name}: {type.Key}.{property.Key} is {string.Join(",", properties[property.Key])}, 1.9.2 wrote {string.Join(",", property.Value)}");
                }
            }
            return written;
        }

        /// <summary>
        /// The kind of every property of every object of a file, by class: "typed:" and the type for a value written by
        /// ISerializable, "ref" for a reference to another object, "number", "list", "bool", ... for a plain value. A null
        /// and a reference count as the same kind ("ref"), the UserData of a curve is either.
        /// </summary>
        private static Dictionary<string, Dictionary<string, HashSet<string>>> Shape(string json)
        {
            Dictionary<string, Dictionary<string, HashSet<string>>> res = new Dictionary<string, Dictionary<string, HashSet<string>>>();
            Dictionary<int, string> types = new Dictionary<int, string>();
            using JsonDocument doc = JsonDocument.Parse(json);
            void CollectTypes(JsonElement e)
            {
                if (e.ValueKind == JsonValueKind.Object)
                {
                    if (e.TryGetProperty("$Type", out JsonElement t) && e.TryGetProperty("$TypeIndex", out JsonElement ti)) types[ti.GetInt32()] = t.GetString()!;
                    foreach (JsonProperty p in e.EnumerateObject()) CollectTypes(p.Value);
                }
                else if (e.ValueKind == JsonValueKind.Array) foreach (JsonElement c in e.EnumerateArray()) CollectTypes(c);
            }
            string Kind(JsonElement v)
            {
                switch (v.ValueKind)
                {
                    case JsonValueKind.Object:
                        if (v.TryGetProperty("$Type", out JsonElement t) && v.TryGetProperty("$Value", out _) && !v.TryGetProperty("$TypeIndex", out _)) return "typed:" + t.GetString();
                        return "object";
                    case JsonValueKind.String: return v.GetString()!.StartsWith("#") ? "ref" : "string";
                    case JsonValueKind.Null: return "ref";
                    case JsonValueKind.Number: return "number";
                    case JsonValueKind.Array: return "list";
                    default: return "bool";
                }
            }
            void Collect(JsonElement e)
            {
                if (e.ValueKind == JsonValueKind.Object)
                {
                    if (e.TryGetProperty("$TypeIndex", out JsonElement ti) && types.TryGetValue(ti.GetInt32(), out string? type))
                    {
                        if (!res.TryGetValue(type, out Dictionary<string, HashSet<string>>? properties)) res[type] = properties = new Dictionary<string, HashSet<string>>();
                        foreach (JsonProperty p in e.EnumerateObject())
                        {
                            if (p.Name.StartsWith("$")) continue;
                            if (!properties.TryGetValue(p.Name, out HashSet<string>? kinds)) properties[p.Name] = kinds = new HashSet<string>();
                            kinds.Add(Kind(p.Value));
                        }
                    }
                    foreach (JsonProperty p in e.EnumerateObject()) Collect(p.Value);
                }
                else if (e.ValueKind == JsonValueKind.Array) foreach (JsonElement c in e.EnumerateArray()) Collect(c);
            }
            CollectTypes(doc.RootElement);
            Collect(doc.RootElement);
            return res;
        }

        private static JsonElement[] ObjectsOfType(JsonDocument doc, string type)
        {
            int index = -1;
            List<JsonElement> res = new List<JsonElement>();
            void Find(JsonElement e)
            {
                if (e.ValueKind == JsonValueKind.Object)
                {
                    if (e.TryGetProperty("$Type", out JsonElement t) && t.GetString() == type) index = e.GetProperty("$TypeIndex").GetInt32();
                    if (index >= 0 && e.TryGetProperty("$TypeIndex", out JsonElement ti) && ti.GetInt32() == index) res.Add(e);
                    foreach (JsonProperty p in e.EnumerateObject()) Find(p.Value);
                }
                else if (e.ValueKind == JsonValueKind.Array) foreach (JsonElement c in e.EnumerateArray()) Find(c);
            }
            Find(doc.RootElement);
            return res.ToArray();
        }

        /// <summary>A face on the offset of a ruled surface, bounded by iso curves of the offset surface (OffsetSurface.FixedCurve).</summary>
        private static Face OffsetFace()
        {
            Ellipse e = Ellipse.Construct();
            e.SetEllipseCenterAxis(GeoPoint.Origin, 5 * GeoVector.XAxis, 3 * GeoVector.YAxis);
            GeoObject.Path p1 = GeoObject.Path.Construct();
            p1.Set(new ICurve[] { e });
            GeoObject.Path p2 = GeoObject.Path.Construct();
            GeoPoint[] pp = { new GeoPoint(-4, -4, 10), new GeoPoint(4, -4, 10), new GeoPoint(4, 4, 10), new GeoPoint(-4, 4, 10) };
            p2.Set(Enumerable.Range(0, 4).Select(i => (ICurve)Line.TwoPoints(pp[i], pp[(i + 1) % 4])).ToArray());
            Face ruled = Make3D.MakeRuledSolid(p1, p2, null).Shells[0].Faces.First(f => f.Surface is RuledSurface);
            return Face.MakeFace(new OffsetSurface(ruled.Surface, 0.5), new BoundingRect(0.1, 0.1, 0.9, 0.9));
        }
        private const double offsetFaceEdgeLength = 28.602848; // made by 1.9.2 and by this version

        /// <summary>
        /// OffsetSurface and its iso curves (OffsetSurface.FixedCurve) are read by 1.9.2 with ISerializable, so they must be
        /// written with typed values, and the iso curve needs the iso curve of the base surface ("FixedCurve"), which this
        /// version does not keep any more.
        /// </summary>
        [TestMethod]
        public void a_face_on_an_offset_surface_is_exchanged_with_version_1_9_2()
        {
            Face fromOldFile = Project.ReadFromFile(CompatFile("offset-face"), "cdb").GetActiveModel().AllObjects.OfType<Face>().Single();
            Assert.IsInstanceOfType(fromOldFile.Surface, typeof(OffsetSurface));
            Assert.AreEqual(offsetFaceEdgeLength, fromOldFile.AllEdges.Sum(e => e.Curve3D.Length), 1e-5, "the iso curves of the file of 1.9.2");

            Face face = OffsetFace();
            Assert.AreEqual(offsetFaceEdgeLength, face.AllEdges.Sum(e => e.Curve3D.Length), 1e-5);
            byte[] written = WrittenInFormatOf192("offset-face", new IGeoObject[] { face });
            using (JsonDocument doc = JsonDocument.Parse(written))
            {
                JsonElement[] curves = ObjectsOfType(doc, "CADability.GeoObject.OffsetSurface+FixedCurve");
                Assert.AreEqual(4, curves.Length, "the four iso curves");
                foreach (JsonElement c in curves) Assert.IsTrue(c.GetProperty("FixedCurve").GetString()!.StartsWith("#"), "the iso curve of the base surface");
            }
            Face read = Project.ReadFromJson(new MemoryStream(written)).GetActiveModel().AllObjects.OfType<Face>().Single();
            Assert.AreEqual(offsetFaceEdgeLength, read.AllEdges.Sum(e => e.Curve3D.Length), 1e-5, "read back");
        }

        /// <summary>
        /// A 2d curve of an intersection which the class of 1.9.2 cannot describe, here one moved by a period, is written as a
        /// <see cref="ProjectedCurve"/> in the format of 1.9.2, which reads it as the projection of the 3d curve in the periods
        /// of "PeriodicDomain". This version reads it back exactly.
        /// </summary>
        [TestMethod]
        public void a_2d_curve_of_an_intersection_moved_by_a_period_is_written_as_a_projection()
        {
            Solid solid = Solid.Subtract(Cylinder(new GeoPoint(0, 0, -10), 5 * GeoVector.XAxis, 20 * GeoVector.ZAxis),
                Cylinder(new GeoPoint(-10, 0, 0), 3 * GeoVector.ZAxis, 20 * GeoVector.XAxis)).First();
            InterpolatedDualSurfaceCurve idsc = solid.Shells[0].Edges.Select(e => e.Curve3D).OfType<InterpolatedDualSurfaceCurve>().First();
            ProjectedCurve moved = (ProjectedCurve)idsc.CurveOnSurface1;
            moved.Move(2.0 * Math.PI, 0.0);
            string json = JsonSerialize.ToString(moved);
            Assert.IsFalse(json.Contains("InterpolatedDualSurfaceCurve+ProjectedCurve"), "not in the class of 1.9.2");
            StringAssert.Contains(json, "\"$Type\":\"CADability.ProjectedCurve\"");
            StringAssert.Contains(json, "\"StartParam\":{\"$Type\":\"Double\"");
            StringAssert.Contains(json, "\"PeriodicDomain\":{\"$Type\":\"CADability.BoundingRect\"");
            ICurve2D read = (ICurve2D)JsonSerialize.FromString(json);
            for (int i = 0; i <= 8; i++) Assert.AreEqual(0.0, moved.PointAt(i / 8.0) | read.PointAt(i / 8.0), 1e-9);

            json = JsonSerialize.ToString(idsc.CurveOnSurface1);
            StringAssert.Contains(json, "\"$Type\":\"CADability.InterpolatedDualSurfaceCurve+ProjectedCurve\"", "unmoved: in the class of 1.9.2");
        }

        /// <summary>
        /// The 2d projection of a general curve onto a plane keeps a modification since the ShapeIt merge, which 1.9.2 does not
        /// know. A modification which keeps lengths and angles is written into the plane, any other one as an approximation.
        /// </summary>
        [TestMethod]
        public void a_modified_projection_onto_a_plane_is_written_without_the_modification()
        {
            GeneralCurve curve = Solid.Subtract(Cylinder(new GeoPoint(0, 0, -10), 5 * GeoVector.XAxis, 20 * GeoVector.ZAxis),
                Cylinder(new GeoPoint(-10, 0, 0), 3 * GeoVector.ZAxis, 20 * GeoVector.XAxis)).First()
                .Shells[0].Edges.Select(e => e.Curve3D).OfType<InterpolatedDualSurfaceCurve>().First();
            ICurve2D projection = curve.GetProjectedCurve(new Plane(new GeoPoint(1, 2, 3), new GeoVector(1, 1, 0), new GeoVector(0, 0, 1)));
            foreach (ModOp2D m in new[] { ModOp2D.Rotate(new GeoPoint2D(1, 2), new SweepAngle(0.7)) * ModOp2D.Translate(3, -1),
                new ModOp2D(-1, 0, 2, 0, 1, 5), ModOp2D.Scale(new GeoPoint2D(0.5, 0.5), 2.0) })
            {
                ICurve2D modified = projection.GetModified(m);
                string json = JsonSerialize.ToString(modified);
                Assert.IsFalse(json.Contains("\"Modify\""), "1.9.2 does not know it");
                ICurve2D read = (ICurve2D)JsonSerialize.FromString(json);
                for (int i = 0; i <= 8; i++)
                {
                    Assert.AreEqual(0.0, modified.PointAt(i / 8.0) | read.PointAt(read.PositionOf(modified.PointAt(i / 8.0))), 1e-5);
                }
            }
        }
    }
}
