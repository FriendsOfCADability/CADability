using CADability.GeoObject;
using Path = System.IO.Path;

namespace CADability.Tests
{
    /// <summary>
    /// The parameter lines v = 0 and v = 1 of a <see cref="RuledSurface"/> are the two curves it is made of.
    /// <see cref="RuledSurface.FixedV"/> returned a blend of both curves (a <see cref="GeneralCurve"/>) there as well, so a
    /// face made by <see cref="Face.MakeFace(ISurface, BoundingRect)"/> had edges whose kind nobody knew: the STEP export
    /// approximated them by a smooth spline across the corners of the curves (1000 poles each), and intersections worked
    /// on approximations. Now these edges are the curves themselves, trimmed to the u range and turned like the outline.
    /// </summary>
    [TestClass]
    public class RuledSurfaceBoundaryEdgeTests
    {
        private static Polyline Zigzag(int corners, double z, double amplitude = 1.0)
        {
            GeoPoint[] points = new GeoPoint[corners + 2];
            for (int i = 0; i < points.Length; i++) points[i] = new GeoPoint(10.0 * i / (corners + 1), i % 2 == 0 ? 0.0 : amplitude, z);
            Polyline p = Polyline.Construct();
            p.SetPoints(points, false);
            return p;
        }

        private static ICurve Curve(string name, double z)
        {
            switch (name)
            {
                case "zigzag3": return Zigzag(3, z);
                case "zigzag50": return Zigzag(50, z);
                case "zigzag36": return Zigzag(36, z);
                case "sine": return BSpline.Approximate(t => new GeoPoint(10 * t, 2 * Math.Sin(2 * Math.PI * t), z), 1e-9);
                case "arc":
                    {
                        Ellipse e = Ellipse.Construct();
                        e.SetArcPlaneCenterRadiusAngles(new Plane(new GeoPoint(5, 0, z), GeoVector.XAxis, GeoVector.YAxis), new GeoPoint(5, 0, z), 5, Math.PI, -Math.PI / 2);
                        return e;
                    }
                // a line, an arc and a line: the parameter of a path runs from segment to segment
                case "path":
                    {
                        Ellipse e = Ellipse.Construct();
                        e.SetArcPlaneCenterRadiusAngles(new Plane(new GeoPoint(5, 0, z), GeoVector.XAxis, GeoVector.YAxis), new GeoPoint(5, 0, z), 2, Math.PI, -Math.PI);
                        GeoObject.Path path = GeoObject.Path.Construct();
                        path.Set(new ICurve[] { Line.TwoPoints(new GeoPoint(0, 0, z), new GeoPoint(3, 0, z)), e, Line.TwoPoints(new GeoPoint(7, 0, z), new GeoPoint(10, 0, z)) });
                        Assert.AreEqual(3, path.CurveCount, "fixture: three segments");
                        return path;
                    }
                default: throw new ArgumentException(name);
            }
        }

        /// <summary>The edge of <paramref name="face"/> whose 2d curve is the line of the given v.</summary>
        private static Edge EdgeAtV(Face face, double v)
        {
            Edge[] found = face.OutlineEdges.Where(e => Math.Abs(e.Curve2D(face).StartPoint.y - v) < 1e-9 && Math.Abs(e.Curve2D(face).EndPoint.y - v) < 1e-9).ToArray();
            Assert.AreEqual(1, found.Length, $"one edge at v = {v}");
            return found[0];
        }

        /// <summary>
        /// The edges at v = 0 and v = 1 of the face on the whole surface are the curves of the surface: the same kind of
        /// curve with the same points at the same parameter (the upper one runs backwards), the other two are the rulings.
        /// </summary>
        [TestMethod]
        [DataRow("zigzag3", "sine")]
        [DataRow("sine", "zigzag50")]
        [DataRow("path", "arc")]
        [DataRow("arc", "zigzag3")]
        public void the_edges_of_the_whole_face_are_the_curves(string first, string second)
        {
            ICurve c1 = Curve(first, 0), c2 = Curve(second, 5);
            RuledSurface ruled = new RuledSurface(c1, c2);
            Face face = Face.MakeFace(ruled, new BoundingRect(0, 0, 1, 1));
            Assert.AreEqual(4, face.OutlineEdges.Length);
            Edge lower = EdgeAtV(face, 0.0), upper = EdgeAtV(face, 1.0);
            Assert.AreEqual(c1.GetType(), lower.Curve3D.GetType(), "the kind of curve at v = 0");
            Assert.AreEqual(c2.GetType(), upper.Curve3D.GetType(), "the kind of curve at v = 1");
            Assert.AreNotSame(c1, lower.Curve3D, "a copy: the edge may be modified");
            Assert.AreNotSame(ruled.FirstCurve, lower.Curve3D);
            for (int i = 0; i <= 97; i++)
            {
                double t = i / 97.0;
                Assert.IsTrue((lower.Curve3D.PointAt(t) | c1.PointAt(t)) < 1e-12, $"v = 0 at {t}");
                Assert.IsTrue((upper.Curve3D.PointAt(t) | c2.PointAt(1.0 - t)) < 1e-12, $"v = 1 at {t}");
            }
            Assert.AreEqual(2, face.OutlineEdges.Count(e => e.Curve3D is Line && e != lower && e != upper), "the rulings are lines");
            Assert.IsTrue(face.CheckConsistency());
        }

        /// <summary>
        /// A face on a part of the u range: the edges are the parts of the curves, they start and end at the points of
        /// the surface, run in the direction of the outline and lie on the curves.
        /// </summary>
        [TestMethod]
        [DataRow("zigzag3", "sine", 0.2, 0.7)]
        [DataRow("zigzag50", "zigzag36", 0.13, 0.91)]
        [DataRow("path", "arc", 0.25, 0.8)] // starts and ends within segments of the path
        [DataRow("sine", "path", 0.0, 0.5)]
        [DataRow("arc", "zigzag3", 0.3, 1.0)]
        public void the_edges_of_a_part_are_the_trimmed_curves(string first, string second, double umin, double umax)
        {
            ICurve c1 = Curve(first, 0), c2 = Curve(second, 5);
            RuledSurface ruled = new RuledSurface(c1, c2);
            Face face = Face.MakeFace(ruled, new BoundingRect(umin, 0, umax, 1));
            Edge lower = EdgeAtV(face, 0.0), upper = EdgeAtV(face, 1.0);
            Assert.AreEqual(c1.GetType(), lower.Curve3D.GetType(), "the kind of curve at v = 0");
            Assert.AreEqual(c2.GetType(), upper.Curve3D.GetType(), "the kind of curve at v = 1");
            Assert.IsTrue((lower.Curve3D.StartPoint | c1.PointAt(umin)) < 1e-9, "start at v = 0");
            Assert.IsTrue((lower.Curve3D.EndPoint | c1.PointAt(umax)) < 1e-9, "end at v = 0");
            Assert.IsTrue((upper.Curve3D.StartPoint | c2.PointAt(umax)) < 1e-9, "start at v = 1");
            Assert.IsTrue((upper.Curve3D.EndPoint | c2.PointAt(umin)) < 1e-9, "end at v = 1");
            double length1 = 0.0, length2 = 0.0;
            foreach ((Edge edge, ICurve curve, double v) in new[] { (lower, c1, 0.0), (upper, c2, 1.0) })
            {
                double last = double.NaN;
                for (int i = 0; i <= 97; i++)
                {
                    GeoPoint p = edge.Curve3D.PointAt(i / 97.0);
                    double u = curve.PositionOf(p);
                    // PositionOf of a spline is not more precise than this
                    Assert.IsTrue((curve.PointAt(u) | p) < 2e-6, $"on the curve at {i / 97.0}, v = {v}");
                    Assert.IsTrue(u > umin - 1e-6 && u < umax + 1e-6, $"within the u range: {u}");
                    if (!(curve is GeoObject.Path) && !(curve is Polyline))
                    {   // the parameter of the part of a smooth curve is linear in u: the same point at the same u. (A path
                        // or a polyline counts its segments, and a part begins and ends with shorter ones.)
                        double t = i / 97.0, uLinear = v == 0.0 ? umin + t * (umax - umin) : umax + t * (umin - umax);
                        Assert.IsTrue((curve.PointAt(uLinear) | p) < 1e-9, $"the point of u = {uLinear}, v = {v}");
                    }
                    // monotonous in u: forward at v = 0, backward at v = 1
                    if (i > 0) Assert.IsTrue(v == 0.0 ? u > last : u < last, $"direction at {i / 97.0}, v = {v}");
                    last = u;
                }
            }
            // the same length as that part of the curve
            ICurve part1 = c1.Clone(), part2 = c2.Clone();
            part1.Trim(umin, umax);
            part2.Trim(umin, umax);
            length1 = part1.Length;
            length2 = part2.Length;
            Assert.AreEqual(length1, lower.Curve3D.Length, 1e-9);
            Assert.AreEqual(length2, upper.Curve3D.Length, 1e-9);
            Assert.IsTrue(face.CheckConsistency());
        }

        /// <summary>
        /// Outside of the curves (u below 0 or above 1) and between them there is no curve to return: the blend as before,
        /// with the points of the surface.
        /// </summary>
        [TestMethod]
        [DataRow(0.0, -0.1, 0.5)]
        [DataRow(1.0, 0.5, 1.2)]
        [DataRow(0.5, 0.0, 1.0)]
        [DataRow(0.5, 1.0, 0.0)]
        public void other_parameter_lines_are_blended(double v, double umin, double umax)
        {
            RuledSurface ruled = new RuledSurface(Curve("sine", 0), Curve("zigzag3", 5));
            ICurve line = ruled.FixedV(v, umin, umax);
            Assert.IsInstanceOfType(line, typeof(GeneralCurve));
            for (int i = 0; i <= 20; i++)
            {
                double t = i / 20.0;
                Assert.IsTrue((line.PointAt(t) | ruled.PointAt(new GeoPoint2D(umin + t * (umax - umin), v))) < 1e-9, $"at {t}");
            }
        }

        /// <summary>
        /// The STEP file of a face between two polylines contains the surface and the two polylines, not two splines of
        /// 1000 poles which round off the corners; the corners are on the edges that are read again.
        /// </summary>
        [TestMethod]
        [DataRow("zigzag50", "zigzag36", 500)] // was 2184 points
        [DataRow("zigzag3", "sine", 600)] // was 730: the polyline as a spline of 190 poles
        public void the_step_export_writes_the_curves(string first, string second, int maxPoints)
        {
            ICurve c1 = Curve(first, 0), c2 = Curve(second, 5);
            RuledSurface ruled = new RuledSurface(c1, c2);
            Face face = Face.MakeFace(ruled, new BoundingRect(0, 0, 1, 1));
            Project project = Project.CreateSimpleProject();
            project.GetActiveModel().Add(face);
            string dir = Path.Combine(Path.GetTempPath(), "CADabilityTests");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, $"ruled-boundary-{first}-{second}.stp");
            if (File.Exists(file)) File.Delete(file);
            new ExportStep().WriteToFile(file, project);
            int points = File.ReadAllText(file).Split(new[] { "CARTESIAN_POINT" }, StringSplitOptions.None).Length - 1;
            Console.WriteLine($"{first} / {second}: {points} points in the file");
            Assert.IsTrue(points <= maxPoints, $"{points} points in the file");

            GeoObjectList read = new ImportStep().Read(file);
            List<Face> faces = new List<Face>();
            void Collect(IGeoObject go)
            {
                if (go is Face f) faces.Add(f);
                else if (go is Shell sh) faces.AddRange(sh.Faces);
                else if (go is Solid so) foreach (Shell s in so.Shells) faces.AddRange(s.Faces);
                else if (go is Block b) foreach (IGeoObject c in b.Children) Collect(c);
            }
            foreach (IGeoObject go in read) Collect(go);
            Assert.AreEqual(1, faces.Count, "one face read");
            foreach (ICurve curve in new[] { c1, c2 })
            {
                if (!(curve is Polyline polyline)) continue;
                foreach (GeoPoint corner in polyline.Vertices)
                {
                    double d = faces[0].AllEdges.Where(e => e.Curve3D != null).Min(e => e.Curve3D.DistanceTo(corner));
                    Assert.IsTrue(d < 1e-9, $"the corner {corner} is {d:g4} away from the edges that were read");
                }
            }
        }

        /// <summary>
        /// The direction at the end of an open polyline is that of its last segment. It was the direction from the last
        /// to the first vertex, and with it the u direction of a ruled surface at u = 1: the face on a polyline was
        /// only consistent because its edge, the blend, had the same wrong direction.
        /// </summary>
        [TestMethod]
        public void the_direction_at_the_end_of_a_polyline()
        {
            Polyline open = Zigzag(3, 0);
            Assert.IsTrue(Precision.SameNotOppositeDirection(open.EndDirection, open.DirectionAt(1.0)), $"open: {open.DirectionAt(1.0)}");
            Assert.IsTrue(Precision.SameNotOppositeDirection(open.StartDirection, open.DirectionAt(0.0)));
            Polyline closed = Polyline.Construct();
            closed.SetPoints(new GeoPoint[] { new GeoPoint(0, 0, 0), new GeoPoint(10, 0, 0), new GeoPoint(10, 6, 0), new GeoPoint(3, 8, 0) }, true);
            Assert.IsTrue(Precision.SameNotOppositeDirection(closed.EndDirection, closed.DirectionAt(1.0)), $"closed: {closed.DirectionAt(1.0)}");
            Assert.IsTrue(Precision.SameNotOppositeDirection(new GeoVector(-3, -8, 0), closed.DirectionAt(1.0)));
        }

        // ---- a solid of such faces ----

        /// <summary>The lower outline (z = 0) of the solid: four sides around a square of 10, each bulged outwards, two with a corner and two smooth.</summary>
        private static ICurve LowerSide(int i)
        {
            GeoPoint[] corners = { new GeoPoint(-5, -5, 0), new GeoPoint(5, -5, 0), new GeoPoint(5, 5, 0), new GeoPoint(-5, 5, 0) };
            GeoPoint a = corners[i], b = corners[(i + 1) % 4];
            GeoVector outwards = (b - a).Normalized ^ GeoVector.ZAxis;
            if (i % 2 == 0)
            {
                Polyline p = Polyline.Construct();
                p.SetPoints(new GeoPoint[] { a, a + 0.5 * (b - a) + 2 * outwards, b }, false);
                return p;
            }
            return BSpline.Approximate(t => a + t * (b - a) + 2 * Math.Sin(Math.PI * t) * outwards, 1e-9);
        }

        /// <summary>The upper outline (z = 10): a square of 6.</summary>
        private static ICurve UpperSide(int i)
        {
            GeoPoint[] corners = { new GeoPoint(-3, -3, 10), new GeoPoint(3, -3, 10), new GeoPoint(3, 3, 10), new GeoPoint(-3, 3, 10) };
            return Line.TwoPoints(corners[i], corners[(i + 1) % 4]);
        }

        private static Solid SolidOfRectangleFaces()
        {
            List<Face> faces = new List<Face>();
            for (int i = 0; i < 4; i++)
            {
                RuledSurface ruled = new RuledSurface(LowerSide(i), UpperSide(i));
                Face side = Face.MakeFace(ruled, new BoundingRect(0, 0, 1, 1));
                Assert.AreEqual(LowerSide(i).GetType(), EdgeAtV(side, 0.0).Curve3D.GetType(), "the edge is the curve");
                faces.Add(side);
            }
            faces.Add(Face.MakeFace(new PlaneSurface(new Plane(new GeoPoint(0, 0, 10), GeoVector.ZAxis)), Enumerable.Range(0, 4).Select(UpperSide)));
            faces.Add(Face.MakeFace(new PlaneSurface(new Plane(GeoPoint.Origin, -GeoVector.ZAxis)), Enumerable.Range(0, 4).Select(LowerSide)));
            Shell[] shells = Make3D.SewFaces(faces.ToArray());
            Assert.AreEqual(1, shells.Length, "one shell");
            Assert.AreEqual(0, shells[0].OpenEdgesExceptPoles.Length, "the shell is closed");
            Assert.IsTrue(shells[0].CheckConsistency(), "the shell is consistent");
            return Solid.MakeSolid(shells[0]);
        }

        /// <summary>The area of the cross section at the height z: the polygon of the points of the four ruled surfaces.</summary>
        private static double SectionArea(double z)
        {
            const int n = 2000; // even: the corner of the polylines at 0.5 is a point
            List<GeoPoint> points = new List<GeoPoint>();
            for (int i = 0; i < 4; i++)
            {
                ICurve lower = LowerSide(i), upper = UpperSide(i);
                for (int j = 0; j < n; j++)
                {
                    GeoPoint p1 = lower.PointAt((double)j / n), p2 = upper.PointAt((double)j / n);
                    points.Add(p1 + z / 10 * (p2 - p1));
                }
            }
            double area = 0.0;
            for (int i = 0; i < points.Count; i++)
            {
                GeoPoint p = points[i], q = points[(i + 1) % points.Count];
                area += (p.x * q.y - q.x * p.y) / 2;
            }
            return area;
        }

        /// <summary>The volume between two heights: the area of the cross section is a quadratic function of z, Simpson's rule is exact.</summary>
        private static double Volume(double z0, double z1) => (z1 - z0) / 6 * (SectionArea(z0) + 4 * SectionArea((z0 + z1) / 2) + SectionArea(z1));

        /// <summary>
        /// The faces made from rectangles on the ruled surfaces sew to a closed solid with the planes of the outlines:
        /// their edges are the same curves.
        /// </summary>
        [TestMethod]
        public void faces_of_rectangles_make_a_solid()
        {
            Solid solid = SolidOfRectangleFaces();
            Assert.AreEqual(Volume(0, 10), solid.Volume(1e-4), 1e-2);
        }

        /// <summary>Boolean operations with a slab through this solid: closed results with the expected volumes.</summary>
        [TestMethod]
        public void booleans_with_the_solid_of_rectangle_faces()
        {
            Solid slab() => Make3D.MakeBox(new GeoPoint(-20, -20, 4), 40 * GeoVector.XAxis, 40 * GeoVector.YAxis, 2 * GeoVector.ZAxis);
            double Sum(Solid[] solids)
            {
                foreach (Solid s in solids)
                {
                    foreach (Shell shell in s.Shells)
                    {
                        Assert.AreEqual(0, shell.OpenEdgesExceptPoles.Length, "the result has open edges");
                        Assert.IsTrue(shell.CheckConsistency(), "the result is not consistent");
                    }
                }
                return solids.Sum(s => s.Volume(1e-4));
            }
            double common = Sum(Solid.Intersect(SolidOfRectangleFaces(), slab()));
            Assert.AreEqual(Volume(4, 6), common, 1e-2, "intersection");
            Solid[] rest = Solid.Subtract(SolidOfRectangleFaces(), slab());
            Assert.AreEqual(2, rest.Length, "the slab cuts the solid in two");
            Assert.AreEqual(Volume(0, 4) + Volume(6, 10), Sum(rest), 1e-2, "difference");
            Solid union = Solid.Unite(SolidOfRectangleFaces(), slab());
            Assert.IsNotNull(union, "union");
            Assert.AreEqual(Volume(0, 10) + 3200 - Volume(4, 6), Sum(new[] { union }), 1e-2, "union");
        }
    }
}
