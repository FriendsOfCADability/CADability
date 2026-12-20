using CADability.GeoObject;
using Path = System.IO.Path;

namespace CADability.Tests
{
    /// <summary>
    /// <see cref="RuledSurface.MakeNurbsSurface(double)"/> is the surface a face on a <see cref="RuledSurface"/> is written
    /// with to a STEP file. It interpolated both curves with 2, 4, 8, ... points and compared the splines with the curves
    /// to decide whether that was enough, but
    /// <list type="bullet">
    /// <item>for two points it compared the middle of the curves only: curves which pass the middle of their chords (a full
    /// sine wave, an S curve) were exported as straight lines, the surface as a bilinear patch;</item>
    /// <item>the splines were parametrized by the chord length, each one by its own, but the knots of the first were used
    /// for both: the second curve was distorted, and the rulings connected other points than those of the ruled
    /// surface.</item>
    /// </list>
    /// </summary>
    [TestClass]
    public class RuledSurfaceNurbsTests
    {
        private static ICurve Curve(string name, double z)
        {
            switch (name)
            {
                case "line": return Line.TwoPoints(new GeoPoint(0, 0, z), new GeoPoint(10, 0, z));
                case "skewLine": return Line.TwoPoints(new GeoPoint(0, 3, z), new GeoPoint(10, -3, z));
                // a full sine wave: the middle of the curve is the middle of its chord
                case "sine": return BSpline.Approximate(t => new GeoPoint(10 * t, 2 * Math.Sin(2 * Math.PI * t), z), 1e-9);
                // three waves: also the points at 1/3 and 2/3 are on the chord
                case "sine3": return BSpline.Approximate(t => new GeoPoint(10 * t, 2 * Math.Sin(6 * Math.PI * t), z), 1e-9);
                // sixteen waves: every point at a multiple of 1/32 is (almost, the spline is an approximation) on the
                // chord, i.e. all points which a subdivision into 8 intervals with checks at their quarter points looks at. (BSpline.Approximate does look there, it
                // returns a line for this wave: the spline is made on a longer range and trimmed.)
                case "sine16":
                    {
                        ICurve wave = BSpline.Approximate(t => new GeoPoint(10 * t, 0.2 * Math.Sin(32 * Math.PI * t), z), 1e-9, 0.0, 1.37);
                        wave.Trim(0.0, 1.0 / 1.37);
                        for (int i = 0; i <= 32; i++) Assert.AreEqual(0.0, wave.PointAt(i / 32.0).y, 1e-4, "fixture: on the chord");
                        Assert.AreEqual(0.2, wave.PointAt(1 / 64.0).y, 1e-4, "fixture: a wave");
                        return wave;
                    }
                // an S curve (smooth step), point symmetric to the middle of its chord
                case "sCurve": return BSpline.Approximate(t => new GeoPoint(10 * t, 4 * t * t * (3 - 2 * t), z), 1e-9);
                // a curve whose parameter does not run proportional to the chord length
                case "uneven": return BSpline.Approximate(t => new GeoPoint(10 * t * t, Math.Sin(3 * t), z), 1e-9);
                case "arc":
                    {
                        Ellipse e = Ellipse.Construct();
                        e.SetArcPlaneCenterRadiusAngles(new Plane(new GeoPoint(5, 0, z), GeoVector.XAxis, GeoVector.YAxis), new GeoPoint(5, 0, z), 5, Math.PI, -Math.PI / 2);
                        return e;
                    }
                // a Z: two corners, the middle of the polyline is the middle of its chord
                case "zigzag":
                    {
                        Polyline p = Polyline.Construct();
                        p.SetPoints(new GeoPoint[] { new GeoPoint(0, 0, z), new GeoPoint(10, 0, z), new GeoPoint(0, 4, z), new GeoPoint(10, 4, z) }, false);
                        return p;
                    }
                default: throw new ArgumentException(name);
            }
        }

        /// <summary>The largest distance between the points of the two surfaces with the same uv.</summary>
        private static double MaxDeviation(ISurface expected, ISurface actual, out GeoPoint2D where)
        {
            double max = 0.0;
            where = GeoPoint2D.Origin;
            const int nu = 997; // a prime: the positions are no interpolation points
            for (int i = 0; i <= nu; i++)
            {
                for (int j = 0; j <= 4; j++)
                {
                    GeoPoint2D uv = new GeoPoint2D((double)i / nu, j / 4.0);
                    double d = expected.PointAt(uv) | actual.PointAt(uv);
                    if (d > max) { max = d; where = uv; }
                }
            }
            return max;
        }

        /// <summary>
        /// The NURBS surface has the uv system of the ruled surface and is the same surface within the precision.
        /// </summary>
        [TestMethod]
        [DataRow("sine", "line")] // was a plane
        [DataRow("line", "sine")]
        [DataRow("sine", "sine3")] // was a plane
        [DataRow("sCurve", "skewLine")] // was a bilinear patch
        [DataRow("sCurve", "sine")]
        [DataRow("sine3", "line")]
        [DataRow("sine16", "line")]
        [DataRow("uneven", "line")] // the rulings were different ones
        [DataRow("line", "uneven")]
        [DataRow("arc", "skewLine")]
        [DataRow("arc", "uneven")]
        [DataRow("line", "skewLine")]
        public void the_nurbs_surface_is_the_ruled_surface(string first, string second)
        {
            RuledSurface ruled = new RuledSurface(Curve(first, 0), Curve(second, 5));
            NurbsSurface nurbs = ruled.MakeNurbsSurface(1e-6);
            double deviation = MaxDeviation(ruled, nurbs, out GeoPoint2D where);
            Assert.IsTrue(deviation < 1.5e-6, $"deviation {deviation:g4} at {where}, {nurbs.Poles.GetLength(0)}x{nurbs.Poles.GetLength(1)} poles");
            Assert.AreEqual(1, nurbs.VDegree, "linear in the direction of the rulings");
        }

        /// <summary>A coarser precision needs fewer poles, a finer one is kept as well.</summary>
        [TestMethod]
        [DataRow(1e-2)]
        [DataRow(1e-4)]
        [DataRow(1e-8)]
        public void the_requested_precision_is_kept(double precision)
        {
            RuledSurface ruled = new RuledSurface(Curve("sine", 0), Curve("uneven", 5));
            NurbsSurface nurbs = ruled.MakeNurbsSurface(precision);
            double deviation = MaxDeviation(ruled, nurbs, out GeoPoint2D where);
            Assert.IsTrue(deviation < 1.5 * precision, $"deviation {deviation:g4} at {where}, {nurbs.Poles.GetLength(0)} poles");
        }

        /// <summary>Two lines need no more than their end points.</summary>
        [TestMethod]
        public void two_lines_make_a_bilinear_patch()
        {
            RuledSurface ruled = new RuledSurface(Curve("line", 0), Curve("skewLine", 5));
            NurbsSurface nurbs = ruled.MakeNurbsSurface(1e-6);
            Assert.AreEqual(2, nurbs.Poles.GetLength(0));
            Assert.AreEqual(2, nurbs.Poles.GetLength(1));
            Assert.AreEqual(1, nurbs.UDegree);
        }

        /// <summary>A zigzag polyline from x = 0 to 10 with <paramref name="corners"/> corners.</summary>
        private static Polyline Zigzag(int corners, double z, double height = 1.0)
        {
            GeoPoint[] v = new GeoPoint[corners + 2];
            for (int i = 0; i < v.Length; i++) v[i] = new GeoPoint(10.0 * i / (v.Length - 1), i % 2 == 0 ? 0.0 : height, z);
            Polyline p = Polyline.Construct();
            p.SetPoints(v, false);
            return p;
        }

        /// <summary>
        /// A path from x = 0 to 10 of <paramref name="segments"/> segments with a corner at every joint: half circles
        /// (scallops), with <paramref name="mixed"/> every third segment is a line and every third a spline (a bump).
        /// </summary>
        private static GeoObject.Path Scallops(int segments, double z, bool mixed)
        {
            ICurve[] curves = new ICurve[segments];
            double w = 10.0 / segments;
            for (int i = 0; i < segments; i++)
            {
                double x0 = i * w;
                if (mixed && i % 3 == 1) curves[i] = Line.TwoPoints(new GeoPoint(x0, 0, z), new GeoPoint(x0 + w, 0, z));
                else if (mixed && i % 3 == 2) curves[i] = BSpline.Approximate(t => new GeoPoint(x0 + w * t * t, w * Math.Sin(Math.PI * t), z), 1e-9);
                else
                {
                    Ellipse e = Ellipse.Construct();
                    GeoPoint c = new GeoPoint(x0 + w / 2, 0, z);
                    e.SetArcPlaneCenterRadiusAngles(new Plane(c, GeoVector.XAxis, GeoVector.YAxis), c, w / 2, Math.PI, -Math.PI);
                    curves[i] = e;
                }
            }
            GeoObject.Path path = GeoObject.Path.Construct();
            path.Set(curves);
            Assert.AreEqual(segments, path.CurveCount, "fixture: all segments connected");
            Assert.IsTrue((path.StartPoint | new GeoPoint(0, 0, z)) < 1e-9 && (path.EndPoint | new GeoPoint(10, 0, z)) < 1e-9, "fixture: runs from 0 to 10");
            return path;
        }

        private static ICurve CornerCurve(string name, double z)
        {
            switch (name)
            {
                case "zigzag2": return Zigzag(2, z, 4.0);
                case "zigzag50": return Zigzag(50, z);
                case "zigzag36": return Zigzag(36, z); // corners at other parameters than those of zigzag50
                case "zigzag500": return Zigzag(500, z, 0.1);
                case "closedPolyline":
                    {
                        Polyline p = Polyline.Construct();
                        p.SetPoints(new GeoPoint[] { new GeoPoint(0, 0, z), new GeoPoint(10, 0, z), new GeoPoint(10, 6, z), new GeoPoint(3, 8, z), new GeoPoint(0, 4, z) }, true);
                        return p;
                    }
                case "scallops7": return Scallops(7, z, false);
                case "scallops50": return Scallops(50, z, false);
                case "scallops500": return Scallops(500, z, false);
                case "mixed9": return Scallops(9, z, true);
                case "mixed51": return Scallops(51, z, true);
                // a spline with corners: knots with the multiplicity of the degree (the exact spline of lines and arcs)
                case "cornerSpline":
                    {
                        BSpline bsp = ExportStep.ToBSpline(Scallops(5, z, false), 1e-6);
                        Assert.IsTrue(bsp.Multiplicities.Skip(1).Take(bsp.Multiplicities.Length - 2).All(m => m == bsp.Degree), "fixture: multiple knots");
                        return bsp;
                    }
                // a path with a polyline as a segment: corners within a segment
                case "nested":
                    {
                        Polyline p = Polyline.Construct();
                        p.SetPoints(new GeoPoint[] { new GeoPoint(0, 0, z), new GeoPoint(2, 3, z), new GeoPoint(3, -1, z), new GeoPoint(5, 0, z) }, false);
                        GeoObject.Path path = GeoObject.Path.Construct();
                        path.Set(new ICurve[] { p, BSpline.Approximate(t => new GeoPoint(5 + 5 * t, 2 * Math.Sin(Math.PI * t), z), 1e-9) });
                        // Path.Set flattens: the same curve either way
                        return path;
                    }
                default: return Curve(name, z);
            }
        }

        /// <summary>The parameters of the corners of the fixtures (both curves), to look exactly there.</summary>
        private static List<double> CornerParameters(params ICurve[] curves)
        {
            List<double> res = new List<double>();
            foreach (ICurve curve in curves)
            {
                int n = 0;
                if (curve is Polyline pl) n = pl.Vertices.Length - (pl.IsClosed ? 0 : 1);
                else if (curve is GeoObject.Path pa) n = pa.CurveCount;
                else if (curve is BSpline bsp && bsp.Multiplicities.Length > 2 && bsp.Multiplicities[1] == bsp.Degree)
                {
                    for (int i = 1; i < bsp.Knots.Length - 1; i++) res.Add(curve.ParameterToPosition(bsp.Knots[i]));
                }
                for (int i = 1; i < n; i++) res.Add((double)i / n);
            }
            return res;
        }

        /// <summary>
        /// Curves with corners: the parameter range is split at the corners of both curves, and the pieces are joined with
        /// multiple knots. The surface is within the precision everywhere, also exactly at the corners and right beside
        /// them, with far fewer poles than a smooth spline needs to round off a single corner (439 poles for the two
        /// corners of a Z; with more corners the 1000 points allowed were used up and the precision was missed).
        /// </summary>
        [TestMethod]
        [DataRow("zigzag2", "line", 4, 1)] // was 439 poles
        [DataRow("zigzag50", "line", 52, 1)] // a corner in one curve only
        [DataRow("line", "zigzag50", 52, 1)]
        [DataRow("zigzag500", "skewLine", 502, 1)]
        [DataRow("zigzag50", "zigzag36", 88, 1)] // corners at different parameters: 51 + 37 pieces, the ends in common
        [DataRow("zigzag50", "zigzag50", 52, 1)] // the same corners
        [DataRow("closedPolyline", "line", 6, 1)]
        [DataRow("zigzag50", "sine", 200, 3)] // corners and a smooth curve
        [DataRow("zigzag500", "sine", 1504, 3)] // 501 pieces of 3 poles and one more
        [DataRow("scallops7", "line", 300, 3)] // a half circle takes 40 poles as a cubic spline at 1e-6
        [DataRow("scallops50", "skewLine", 1400, 3)]
        [DataRow("scallops500", "line", 8000, 3)] // 15 poles for each of the 500 half circles of radius 0.01
        [DataRow("scallops50", "zigzag36", 1400, 3)]
        [DataRow("mixed9", "line", 300, 3)]
        [DataRow("mixed51", "uneven", 1000, 3)]
        [DataRow("mixed9", "zigzag2", 300, 3)]
        [DataRow("cornerSpline", "line", 300, 3)]
        [DataRow("nested", "arc", 80, 3)]
        public void corners_are_kept(string first, string second, int maxPoles, int uDegree)
        {
            ICurve c1 = CornerCurve(first, 0), c2 = CornerCurve(second, 5);
            RuledSurface ruled = new RuledSurface(c1, c2);
            NurbsSurface nurbs = ruled.MakeNurbsSurface(1e-6);
            int poles = nurbs.Poles.GetLength(0);
            Console.WriteLine($"{first} / {second}: {poles} x {nurbs.Poles.GetLength(1)} poles, degree {nurbs.UDegree}");
            double deviation = MaxDeviation(ruled, nurbs, out GeoPoint2D where);
            Assert.IsTrue(deviation < 1.5e-6, $"deviation {deviation:g4} at {where}, {poles} poles");
            List<double> corners = CornerParameters(ruled.FirstCurve, ruled.SecondCurve);
            Assert.IsTrue(corners.Count > 0, "fixture: there are corners");
            foreach (double corner in corners)
            {
                foreach (double u in new double[] { corner, corner - 1e-9, corner + 1e-9, corner - 1e-6, corner + 1e-6, corner - 1e-4, corner + 1e-4 })
                {
                    foreach (double v in new double[] { 0.0, 0.5, 1.0 })
                    {
                        GeoPoint2D uv = new GeoPoint2D(u, v);
                        double d = ruled.PointAt(uv) | nurbs.PointAt(uv);
                        Assert.IsTrue(d < 1.5e-6, $"deviation {d:g4} at the corner {corner}, uv = {uv}, {poles} poles");
                    }
                }
            }
            Assert.IsTrue(poles <= maxPoles, $"{poles} poles, expected at most {maxPoles}");
            Assert.AreEqual(uDegree, nurbs.UDegree);
            Assert.AreEqual(1, nurbs.VDegree, "linear in the direction of the rulings");
        }

        /// <summary>Two polylines make a strip of bilinear patches, which is the ruled surface exactly.</summary>
        [TestMethod]
        public void polylines_make_an_exact_strip()
        {
            RuledSurface ruled = new RuledSurface(CornerCurve("zigzag50", 0), CornerCurve("zigzag36", 5));
            NurbsSurface nurbs = ruled.MakeNurbsSurface(1e-6);
            double deviation = MaxDeviation(ruled, nurbs, out GeoPoint2D where);
            Assert.IsTrue(deviation < 1e-13, $"deviation {deviation:g4} at {where}");
        }

        /// <summary>The corner is a corner of the NURBS surface: the direction in u jumps there as it does on the curve.</summary>
        [TestMethod]
        [DataRow("zigzag2", "sine")]
        [DataRow("scallops7", "line")] // held before as well: 991 poles around seven corners
        public void the_tangent_breaks_at_the_corner(string first, string second)
        {
            RuledSurface ruled = new RuledSurface(CornerCurve(first, 0), CornerCurve(second, 5));
            NurbsSurface nurbs = ruled.MakeNurbsSurface(1e-6);
            foreach (double corner in CornerParameters(ruled.FirstCurve))
            {
                foreach (double u in new double[] { corner - 1e-7, corner + 1e-7 })
                {
                    // the derivatives themselves, not only their directions: both surfaces have the same uv system
                    GeoVector expected = ruled.UDirection(new GeoPoint2D(u, 0)), actual = nurbs.UDirection(new GeoPoint2D(u, 0));
                    Assert.IsTrue((expected - actual).Length < 1e-3 * expected.Length, $"direction {actual} instead of {expected} at u = {u}");
                }
            }
        }

        /// <summary>
        /// A face on a ruled surface with corners is written to a STEP file and read again: the points of the ruled
        /// surface, those on the creases included, are on the faces that were read.
        /// </summary>
        [TestMethod]
        [DataRow("zigzag50", "sine", 200)]
        [DataRow("mixed9", "zigzag2", 300)]
        [DataRow("zigzag50", "zigzag36", 88)]
        public void the_step_export_keeps_the_corners(string first, string second, int maxPoles)
        {
            RuledSurface ruled = new RuledSurface(CornerCurve(first, 0), CornerCurve(second, 5));
            Face face = Face.MakeFace(ruled, new BoundingRect(0, 0, 1, 1));
            Project project = Project.CreateSimpleProject();
            project.GetActiveModel().Add(face);
            string dir = Path.Combine(Path.GetTempPath(), "CADabilityTests");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, $"ruled-corners-{first}-{second}.stp");
            if (File.Exists(file)) File.Delete(file);
            new ExportStep().WriteToFile(file, project);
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
            // The surface comes back with its uv system, so the points are compared at the same uv. (The foot point of
            // NurbsSurface.PositionOf is not reliable on a surface with creases, it would not show what the file contains.)
            NurbsSurface surface = faces[0].Surface as NurbsSurface;
            Assert.IsNotNull(surface, "a NURBS surface read");
            List<double> us = CornerParameters(ruled.FirstCurve, ruled.SecondCurve);
            Assert.IsTrue(us.Count > 0, "fixture: there are corners");
            for (int i = 0; i <= 997; i++) us.Add(i / 997.0);
            double max = 0.0;
            foreach (double u in us)
            {
                for (int j = 0; j <= 4; j++)
                {
                    GeoPoint2D uv = new GeoPoint2D(u, j / 4.0);
                    max = Math.Max(max, surface.PointAt(uv) | ruled.PointAt(uv));
                }
            }
            Assert.IsTrue(max < 2e-6, $"the surface read from the file deviates by {max:g4}, {surface.Poles.GetLength(0)} poles");
            Assert.IsTrue(surface.Poles.GetLength(0) <= maxPoles, $"{surface.Poles.GetLength(0)} poles in the file");
        }

        /// <summary>
        /// A face on the ruled surface between a full sine wave and a line is written to a STEP file and read again: the
        /// points of the ruled surface are on the surface that was read. It was a plane.
        /// </summary>
        [TestMethod]
        public void the_step_export_keeps_the_surface()
        {
            RuledSurface ruled = new RuledSurface(Curve("sine", 0), Curve("line", 5));
            Face face = Face.MakeFace(ruled, new BoundingRect(0, 0, 1, 1));
            Project project = Project.CreateSimpleProject();
            project.GetActiveModel().Add(face);
            string dir = Path.Combine(Path.GetTempPath(), "CADabilityTests");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "ruled-sine-face.stp");
            if (File.Exists(file)) File.Delete(file);
            new ExportStep().WriteToFile(file, project);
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
            ISurface surface = faces[0].Surface;
            double max = 0.0;
            for (int i = 0; i <= 40; i++)
            {
                for (int j = 0; j <= 4; j++)
                {
                    GeoPoint p = ruled.PointAt(new GeoPoint2D(i / 40.0, j / 4.0));
                    max = Math.Max(max, surface.PointAt(surface.PositionOf(p)) | p);
                }
            }
            Assert.IsTrue(max < 1e-5, $"the surface read from the file deviates by {max:g4}");
        }
    }
}
