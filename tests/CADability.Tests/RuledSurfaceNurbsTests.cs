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
                case "sixthArc":
                    {
                        Ellipse e = Ellipse.Construct();
                        e.SetArcPlaneCenterRadiusAngles(new Plane(new GeoPoint(5, 0, z), GeoVector.XAxis, GeoVector.YAxis), new GeoPoint(5, 0, z), 4, Math.PI, -Math.PI / 3);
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
        [DataRow("arc", "sixthArc")] // arcs with different sweep angles: no common rational parametrisation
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
        /// A curve of an application: only <see cref="ICurve.PointAt"/> and <see cref="ICurve.DirectionAt"/> tell where it
        /// has a corner.
        /// </summary>
        private class FunctionCurve : GeneralCurve
        {
            private readonly Func<double, GeoPoint> point;
            private readonly Func<double, GeoVector> direction;
            public FunctionCurve(Func<double, GeoPoint> point, Func<double, GeoVector> direction)
            {
                this.point = point;
                this.direction = direction;
            }
            protected override double[] GetBasePoints() => new double[] { 0.0, 0.25, 0.5, 0.75, 1.0 };
            public override GeoPoint PointAt(double position) => point(position);
            public override GeoVector DirectionAt(double position) => direction(position);
            public override void Reverse() => throw new NotSupportedException();
            public override ICurve[] Split(double position) => throw new NotSupportedException();
            public override void Trim(double startPos, double endPos) => throw new NotSupportedException();
            public override void Modify(ModOp m) => throw new NotSupportedException();
            public override IGeoObject Clone() => new FunctionCurve(point, direction);
            public override void CopyGeometry(IGeoObject toCopyFrom) { }
        }

        /// <summary>
        /// Curves with corners which are neither a path nor a polyline nor a spline, and the parameters of their corners.
        /// </summary>
        private static ICurve OtherCornerCurve(string name, double z, out double[] corners)
        {
            const double c = 1.0 / Math.PI; // no parameter an equidistant subdivision meets
            switch (name)
            {
                // a curve of constant v of another ruled surface, between a polyline and a smooth curve
                case "intermediate":
                    {
                        RuledSurface other = new RuledSurface(Zigzag(50, z), Curve("sine", z + 1));
                        ICurve res = other.FixedV(0.4, 0.0, 1.0);
                        Assert.IsFalse(res is Polyline || res is BSpline || res is GeoObject.Path, "fixture: a curve of the ruled surface");
                        corners = Enumerable.Range(1, 50).Select(i => i / 51.0).ToArray();
                        return res;
                    }
                // the same, a part of it and reversed
                case "intermediatePart":
                    {
                        RuledSurface other = new RuledSurface(Zigzag(50, z), Curve("sine", z + 1));
                        ICurve res = other.FixedV(0.4, 0.9, 0.15);
                        corners = Enumerable.Range(1, 50).Select(i => (i / 51.0 - 0.9) / (0.15 - 0.9)).Where(u => u > 0.0 && u < 1.0).ToArray();
                        Assert.AreEqual(38, corners.Length, "fixture: the corners within the part");
                        return res;
                    }
                // a curve of constant v between two such curves: nested
                case "intermediateNested":
                    {
                        RuledSurface inner = new RuledSurface(Zigzag(4, z), Curve("sine", z + 1));
                        RuledSurface outer = new RuledSurface(inner.FixedV(0.5, 0.0, 1.0), Zigzag(6, z + 2));
                        corners = new double[] { 0.2, 0.4, 0.6, 0.8, 1 / 7.0, 2 / 7.0, 3 / 7.0, 4 / 7.0, 5 / 7.0, 6 / 7.0 };
                        return outer.FixedV(0.5, 0.0, 1.0);
                    }
                // a single corner in a curved curve
                case "kink":
                    corners = new double[] { c };
                    return new FunctionCurve(t => new GeoPoint(10 * t, 3 * Math.Abs(t - c) + Math.Sin(3 * t), z),
                        t => new GeoVector(10, 3 * Math.Sign(t - c) + 3 * Math.Cos(3 * t), 0));
                // two lines
                case "kinkOfLines":
                    corners = new double[] { c };
                    return new FunctionCurve(t => new GeoPoint(10 * t, 3 * Math.Abs(t - c), z), t => new GeoVector(10, 3 * Math.Sign(t - c), 0));
                // corners where an equidistant subdivision has its points
                case "kinksAtNodes":
                    corners = new double[] { 0.25, 0.5 };
                    return new FunctionCurve(t => new GeoPoint(10 * t, 3 * Math.Abs(t - 0.5) - 2 * Math.Abs(t - 0.25) + Math.Sin(3 * t), z),
                        t => new GeoVector(10, 3 * Math.Sign(t - 0.5) - 2 * Math.Sign(t - 0.25) + 3 * Math.Cos(3 * t), 0));
                // no corner of the curve, it is a line, but its speed jumps: a crease of the ruled surface
                case "speedJump":
                    corners = new double[] { c };
                    return new FunctionCurve(t => new GeoPoint(t < c ? 20 * t : 20 * c + (10 - 20 * c) * (t - c) / (1 - c), 0, z),
                        t => new GeoVector(t < c ? 20 : (10 - 20 * c) / (1 - c), 0, 0));
                // twenty corners
                case "manyKinks":
                    corners = Enumerable.Range(1, 20).Select(i => i / 20.5).ToArray();
                    return new FunctionCurve(t => new GeoPoint(10 * t, Math.Abs(Math.Sin(20.5 * Math.PI * t)), z),
                        t => new GeoVector(10, 20.5 * Math.PI * Math.Cos(20.5 * Math.PI * t) * Math.Sign(Math.Sin(20.5 * Math.PI * t)), 0));
                default: throw new ArgumentException(name);
            }
        }

        /// <summary>
        /// Corners of curves which do not tell where they are (<see cref="OtherCornerCurve"/>): a curve of constant v of
        /// another ruled surface knows the corners of its curves, and in any other curve a corner is found where the
        /// approximation does not converge, by the jump of <see cref="ICurve.DirectionAt"/>. Such a corner was rounded
        /// off with hundreds of poles, and with twenty of them the precision was missed.
        /// </summary>
        [TestMethod]
        [DataRow("intermediate", "line", 250, 3)] // was 1064 poles and 0.09 off
        [DataRow("intermediatePart", "sine", 250, 3)]
        [DataRow("intermediateNested", "line", 80, 3)]
        [DataRow("kink", "line", 40, 3)] // was 165 poles
        [DataRow("line", "kink", 40, 3)]
        [DataRow("kink", "sine", 100, 3)]
        [DataRow("kinkOfLines", "skewLine", 3, 1)] // exact
        [DataRow("kinksAtNodes", "line", 40, 3)]
        [DataRow("speedJump", "sine", 100, 3)]
        [DataRow("manyKinks", "line", 950, 3)] // 21 half waves; was 1064 poles and 5e-3 off
        [DataRow("manyKinks", "zigzag36", 950, 3)] // was 2675 poles
        public void corners_of_other_curves_are_kept(string first, string second, int maxPoles, int uDegree)
        {
            List<double> corners = new List<double>();
            ICurve Make(string name, double z)
            {
                try
                {
                    ICurve res = OtherCornerCurve(name, z, out double[] c);
                    corners.AddRange(c);
                    return res;
                }
                catch (ArgumentException)
                {
                    return CornerCurve(name, z);
                }
            }
            RuledSurface ruled = new RuledSurface(Make(first, 0), Make(second, 5));
            NurbsSurface nurbs = ruled.MakeNurbsSurface(1e-6);
            int poles = nurbs.Poles.GetLength(0);
            Console.WriteLine($"{first} / {second}: {poles} x {nurbs.Poles.GetLength(1)} poles, degree {nurbs.UDegree}");
            double deviation = MaxDeviation(ruled, nurbs, out GeoPoint2D where);
            Assert.IsTrue(deviation < 1.5e-6, $"deviation {deviation:g4} at {where}, {poles} poles");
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
                // the corner is a corner of the NURBS surface: the derivative in u jumps as it does on the ruled surface
                foreach (double u in new double[] { corner - 1e-7, corner + 1e-7 })
                {
                    foreach (double v in new double[] { 0.0, 1.0 })
                    {
                        GeoVector expected = ruled.UDirection(new GeoPoint2D(u, v)), actual = nurbs.UDirection(new GeoPoint2D(u, v));
                        Assert.IsTrue((expected - actual).Length < 1e-3 * expected.Length, $"direction {actual} instead of {expected} at u = {u}, v = {v}");
                    }
                }
            }
            Assert.IsTrue(poles <= maxPoles, $"{poles} poles, expected at most {maxPoles}");
            Assert.AreEqual(uDegree, nurbs.UDegree);
        }

        /// <summary>
        /// A smooth curve with a narrow bend is not taken for a curve with a corner: the surface has the same poles as
        /// before the corners of unknown curves were looked for.
        /// </summary>
        [TestMethod]
        public void a_narrow_bend_is_no_corner()
        {
            // a hyperbola-like bend of radius 1e-4 at t = 1/pi
            const double c = 1.0 / Math.PI, r = 1e-4;
            ICurve bend = new FunctionCurve(t => new GeoPoint(10 * t, 3 * Math.Sqrt((t - c) * (t - c) + r * r), 0),
                t => new GeoVector(10, 3 * (t - c) / Math.Sqrt((t - c) * (t - c) + r * r), 0));
            RuledSurface ruled = new RuledSurface(bend, Curve("line", 5));
            NurbsSurface nurbs = ruled.MakeNurbsSurface(1e-6);
            double deviation = MaxDeviation(ruled, nurbs, out GeoPoint2D where);
            Assert.IsTrue(deviation < 1.5e-6, $"deviation {deviation:g4} at {where}");
            double[] uKnots = nurbs.UKnots; // flat
            for (int i = nurbs.UDegree + 1; i < uKnots.Length - nurbs.UDegree - 2; i++) Assert.IsTrue(uKnots[i + 1] > uKnots[i], $"a simple knot at {uKnots[i]}");
            Console.WriteLine($"{nurbs.Poles.GetLength(0)} poles");
        }

        private static Ellipse Arc(GeoPoint center, GeoVector dirX, GeoVector dirY, double radiusX, double radiusY, double startDeg, double sweepDeg)
        {
            Ellipse e = Ellipse.Construct();
            Plane pln = new Plane(center, dirX, dirY);
            if (radiusX == radiusY) e.SetArcPlaneCenterRadiusAngles(pln, center, radiusX, startDeg * Math.PI / 180.0, sweepDeg * Math.PI / 180.0);
            else e.SetEllipseArcCenterAxis(center, radiusX * pln.DirectionX, radiusY * pln.DirectionY, startDeg * Math.PI / 180.0, sweepDeg * Math.PI / 180.0);
            return e;
        }

        private static GeoObject.Path PathOf(params ICurve[] curves)
        {
            GeoObject.Path path = GeoObject.Path.Construct();
            path.Set(curves);
            Assert.AreEqual(curves.Length, path.CurveCount, "fixture: all segments connected");
            return path;
        }

        /// <summary>Pairs of curves whose arcs meet arcs with the same sweep angle.</summary>
        private static (ICurve, ICurve) ArcPair(string name)
        {
            GeoVector tilted = new GeoVector(0.1, 1, 0.3).Normalized;
            switch (name)
            {
                // two full circles in different planes with different radii: no cone
                case "circles":
                    return (Arc(new GeoPoint(0, 0, 0), GeoVector.XAxis, GeoVector.YAxis, 50, 50, 0, 360),
                        Arc(new GeoPoint(5, 3, 40), GeoVector.XAxis, tilted, 30, 30, 20, 360));
                // arcs running in opposite senses, with different start angles
                case "arcs":
                    return (Arc(new GeoPoint(0, 0, 0), GeoVector.XAxis, GeoVector.YAxis, 5, 5, 10, 120),
                        Arc(new GeoPoint(1, 0, 4), GeoVector.XAxis, tilted, 3, 3, 200, -120));
                case "smallArcs":
                    return (Arc(new GeoPoint(0, 0, 0), GeoVector.XAxis, GeoVector.YAxis, 5, 5, 10, 17),
                        Arc(new GeoPoint(1, 0, 4), GeoVector.XAxis, tilted, 3, 3, 30, 17));
                case "circleAndEllipse":
                    return (Arc(new GeoPoint(0, 0, 0), GeoVector.XAxis, GeoVector.YAxis, 5, 5, 0, 270),
                        Arc(new GeoPoint(1, 0, 4), GeoVector.XAxis, tilted, 6, 2, 45, 270));
                // a slot-like outline and its offset: lines and quarter circles
                case "roundedCorners":
                    {
                        ICurve Outline(double d, double z)
                        {
                            Line l1 = Line.TwoPoints(new GeoPoint(0, -d, z), new GeoPoint(10, -d, z));
                            Ellipse a = Arc(new GeoPoint(10, 2, z), GeoVector.XAxis, GeoVector.YAxis, 2 + d, 2 + d, -90, 90);
                            Line l2 = Line.TwoPoints(new GeoPoint(12 + d, 2, z), new GeoPoint(12 + d, 8, z));
                            return PathOf(l1, a, l2);
                        }
                        return (Outline(0, 0), Outline(1, 3));
                    }
                // arcs and other curves: the arcs are exact, the rest is approximated
                case "arcsAndSplines":
                    {
                        ICurve Outline(double d, double z)
                        {
                            Ellipse a = Arc(new GeoPoint(0, 0, z), GeoVector.XAxis, GeoVector.YAxis, 2 + d, 2 + d, 180, -180);
                            BSpline b = BSpline.Approximate(t => new GeoPoint(2 + d + 5 * t, (1 + d) * Math.Sin(Math.PI * t), z), 1e-9);
                            return PathOf(a, b);
                        }
                        return (Outline(0, 0), Outline(1, 3));
                    }
                // one curve has a corner within the arc of the other one: two parts of the arc
                case "arcAndTwoArcs":
                    return (Arc(new GeoPoint(0, 0, 0), GeoVector.XAxis, GeoVector.YAxis, 5, 5, 0, 180),
                        PathOf(Arc(new GeoPoint(0, 0, 4), GeoVector.XAxis, GeoVector.YAxis, 3, 3, 0, 90), Arc(new GeoPoint(0, 1, 4), GeoVector.XAxis, GeoVector.YAxis, 2, 2, 90, 90)));
                default: throw new ArgumentException(name);
            }
        }

        /// <summary>
        /// Where an arc is opposite to an arc with the same sweep angle, the surface between them is exact: rational
        /// quadratic pieces of at most 90 degrees, the same weights for both curves, so the rulings connect the same
        /// angles as those of the ruled surface. (They were approximated by cubic splines, two circles of radius 50 and
        /// 30 with 133 poles each.) Within such a piece the parameter u of the NURBS surface is not proportional to the
        /// angle, so the points are compared on the rulings, not at the same uv.
        /// </summary>
        [TestMethod]
        [DataRow("circles", 9, 2)] // was 133 x 2 poles
        [DataRow("arcs", 5, 2)]
        [DataRow("smallArcs", 3, 2)]
        [DataRow("circleAndEllipse", 7, 2)]
        [DataRow("roundedCorners", 7, 2)]
        [DataRow("arcAndTwoArcs", 5, 2)]
        [DataRow("arcsAndSplines", 60, 3)]
        public void arcs_with_the_same_sweep_are_exact(string name, int maxPoles, int uDegree)
        {
            (ICurve c1, ICurve c2) = ArcPair(name);
            RuledSurface ruled = new RuledSurface(c1, c2);
            NurbsSurface nurbs = ruled.MakeNurbsSurface(1e-6);
            int poles = nurbs.Poles.GetLength(0);
            Console.WriteLine($"{name}: {poles} x {nurbs.Poles.GetLength(1)} poles, degree {nurbs.UDegree}");
            double size = (c1.GetExtent() + c2.GetExtent()).Size;
            double last = 0.0;
            const int n = 499;
            for (int i = 1; i < n; i++)
            {
                double u = (double)i / n;
                GeoPoint p1 = nurbs.PointAt(new GeoPoint2D(u, 0)), p2 = nurbs.PointAt(new GeoPoint2D(u, 1));
                // the ends of the ruling of the NURBS surface are on the curves at the same parameter: it is a ruling of the ruled surface
                double u1 = c1.PositionOf(p1), u2 = c2.PositionOf(p2);
                bool arcs = c1 is Ellipse || (c1 is GeoObject.Path path && path.Curve(Math.Min(path.CurveCount - 1, (int)(u1 * path.CurveCount))) is Ellipse);
                Assert.IsTrue((c1.PointAt(u1) | p1) < (arcs ? 1e-12 : 1.5e-6 / size) * size, $"u = {u}: {c1.PointAt(u1) | p1:g4} off the first curve");
                Assert.IsTrue((c2.PointAt(u2) | p2) < (arcs ? 1e-12 : 1.5e-6 / size) * size, $"u = {u}: {c2.PointAt(u2) | p2:g4} off the second curve");
                Assert.AreEqual(u1, u2, arcs ? 1e-12 : 1e-6, $"u = {u}: the ruling connects other points");
                Assert.IsTrue(u1 > last, $"u = {u}: the surface runs back");
                Assert.AreEqual(u, u1, 0.02, "the parameter is close to the one of the ruled surface");
                last = u1;
                foreach (double v in new double[] { 0.3, 0.5 })
                {
                    Assert.IsTrue((nurbs.PointAt(new GeoPoint2D(u, v)) | ruled.PointAt(new GeoPoint2D(u1, v))) < (arcs ? 1e-12 : 1.5e-6 / size) * size, $"uv = ({u}, {v}): off the ruled surface");
                }
            }
            foreach (double u in new double[] { 0.0, 1.0 })
            {
                foreach (double v in new double[] { 0.0, 0.5, 1.0 })
                {
                    Assert.IsTrue((nurbs.PointAt(new GeoPoint2D(u, v)) | ruled.PointAt(new GeoPoint2D(u, v))) < 1e-12 * size, $"the corner ({u}, {v})");
                }
            }
            Assert.IsTrue(poles <= maxPoles, $"{poles} poles, expected at most {maxPoles}");
            Assert.AreEqual(uDegree, nurbs.UDegree);
            Assert.AreEqual(1, nurbs.VDegree, "linear in the direction of the rulings");
        }

        /// <summary>
        /// The face between two arcs is written to a STEP file as a rational surface of 5 x 2 poles and read again
        /// as the same surface.
        /// </summary>
        [TestMethod]
        public void the_step_export_writes_arcs_exactly()
        {
            (ICurve c1, ICurve c2) = ArcPair("arcs");
            RuledSurface ruled = new RuledSurface(c1, c2);
            NurbsSurface written = ruled.MakeNurbsSurface(1e-6);
            Face face = Face.MakeFace(ruled, new BoundingRect(0, 0, 1, 1));
            Project project = Project.CreateSimpleProject();
            project.GetActiveModel().Add(face);
            string dir = Path.Combine(Path.GetTempPath(), "CADabilityTests");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "ruled-arcs.stp");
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
            NurbsSurface surface = faces[0].Surface as NurbsSurface;
            Assert.IsNotNull(surface, "a NURBS surface read");
            Assert.AreEqual(5, surface.Poles.GetLength(0), "poles in the file");
            Assert.AreEqual(2, surface.UDegree);
            for (int i = 0; i <= 200; i++)
            {
                for (int j = 0; j <= 4; j++)
                {
                    GeoPoint2D uv = new GeoPoint2D(i / 200.0, j / 4.0);
                    Assert.IsTrue((surface.PointAt(uv) | written.PointAt(uv)) < 1e-9, $"the surface read differs at {uv}");
                }
                // the ends of the ruling are on the arcs at the same angle
                GeoPoint p1 = surface.PointAt(new GeoPoint2D(i / 200.0, 0)), p2 = surface.PointAt(new GeoPoint2D(i / 200.0, 1));
                Assert.IsTrue((c1.PointAt(c1.PositionOf(p1)) | p1) < 1e-9 && (c2.PointAt(c2.PositionOf(p2)) | p2) < 1e-9, "on the arcs");
                Assert.AreEqual(c1.PositionOf(p1), c2.PositionOf(p2), 1e-9, "the same angle");
            }
        }

        /// <summary>A rectangle with rounded corners: four lines and four quarter circles.</summary>
        private static GeoObject.Path RoundedRectangle(double cx, double cy, double width, double height, double radius, double z)
        {
            double x0 = cx - width / 2, x1 = cx + width / 2, y0 = cy - height / 2, y1 = cy + height / 2, r = radius;
            GeoPoint P(double x, double y) => new GeoPoint(x, y, z);
            return PathOf(
                Line.TwoPoints(P(x0 + r, y0), P(x1 - r, y0)), Arc(P(x1 - r, y0 + r), GeoVector.XAxis, GeoVector.YAxis, r, r, -90, 90),
                Line.TwoPoints(P(x1, y0 + r), P(x1, y1 - r)), Arc(P(x1 - r, y1 - r), GeoVector.XAxis, GeoVector.YAxis, r, r, 0, 90),
                Line.TwoPoints(P(x1 - r, y1), P(x0 + r, y1)), Arc(P(x0 + r, y1 - r), GeoVector.XAxis, GeoVector.YAxis, r, r, 90, 90),
                Line.TwoPoints(P(x0, y1 - r), P(x0, y0 + r)),
                Arc(P(x0 + r, y0 + r), GeoVector.XAxis, GeoVector.YAxis, r, r, 180, 90));
        }

        /// <summary>
        /// The solid between two rectangles with rounded corners of different radii (a loft): its four faces between
        /// the quarter circles are ruled surfaces between two arcs, no cones. They are written to the STEP file as
        /// rational surfaces of 3 x 2 poles, and the solid is read again with the same volume.
        /// </summary>
        [TestMethod]
        public void the_step_export_of_a_loft_with_rounded_corners()
        {
            Solid solid = Make3D.MakeRuledSolid(RoundedRectangle(0, 0, 40, 20, 4, 0), RoundedRectangle(3, 1, 30, 16, 2, 10), null);
            Assert.IsNotNull(solid, "fixture: the loft");
            Face[] ruled = solid.Shells[0].Faces.Where(f => f.Surface is RuledSurface).ToArray();
            Assert.AreEqual(4, ruled.Length, "fixture: four ruled faces between the arcs");
            foreach (Face f in ruled)
            {
                NurbsSurface nurbs = (f.Surface as RuledSurface).MakeNurbsSurface(1e-6);
                Assert.AreEqual(3, nurbs.Poles.GetLength(0), "a single rational piece"); // was 25 poles
                Assert.AreEqual(2, nurbs.UDegree);
            }
            Project project = Project.CreateSimpleProject();
            project.GetActiveModel().Add(solid);
            string dir = Path.Combine(Path.GetTempPath(), "CADabilityTests");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "ruled-rounded-loft.stp");
            if (File.Exists(file)) File.Delete(file);
            new ExportStep().WriteToFile(file, project);
            string text = File.ReadAllText(file);
            Console.WriteLine($"{new FileInfo(file).Length} bytes");
            Assert.AreEqual(4, System.Text.RegularExpressions.Regex.Matches(text, "RATIONAL_B_SPLINE_SURFACE").Count, "rational surfaces in the file");
            GeoObjectList read = new ImportStep().Read(file);
            Solid readSolid = read.OfType<Solid>().SingleOrDefault();
            Assert.IsNotNull(readSolid, "a solid read");
            Assert.AreEqual(10, readSolid.Shells[0].Faces.Length, "faces read");
            double expected = solid.Volume(1e-4), actual = readSolid.Volume(1e-4);
            Console.WriteLine($"volume {expected} written, {actual} read");
            Assert.AreEqual(expected, actual, 1e-3 * expected, "the volume of the solid read");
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
