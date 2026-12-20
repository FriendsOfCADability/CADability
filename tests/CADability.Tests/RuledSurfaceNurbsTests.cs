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

        /// <summary>
        /// A curve with corners cannot be followed by a smooth spline: the interpolation points are concentrated at the
        /// corners, where the spline rounds them off within the precision, and the number of poles stays limited.
        /// </summary>
        [TestMethod]
        public void corners_are_approximated_closely()
        {
            RuledSurface ruled = new RuledSurface(Curve("zigzag", 0), Curve("line", 5));
            NurbsSurface nurbs = ruled.MakeNurbsSurface(1e-6);
            double deviation = MaxDeviation(ruled, nurbs, out GeoPoint2D where);
            Assert.IsTrue(deviation < 1.5e-6, $"deviation {deviation:g4} at {where}, {nurbs.Poles.GetLength(0)} poles");
            // right at the corners (the parameter of a polyline counts its segments)
            foreach (double u in new double[] { 1 / 3.0, 2 / 3.0, 1 / 3.0 - 1e-7, 1 / 3.0 + 1e-7, 2 / 3.0 - 1e-9, 2 / 3.0 + 1e-5 })
            {
                GeoPoint2D uv = new GeoPoint2D(u, 0);
                Assert.IsTrue((ruled.PointAt(uv) | nurbs.PointAt(uv)) < 1.5e-6, $"deviation {ruled.PointAt(uv) | nurbs.PointAt(uv):g4} at the corner, u = {u}");
            }
            Assert.IsTrue(nurbs.Poles.GetLength(0) <= 1000, $"{nurbs.Poles.GetLength(0)} poles");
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
