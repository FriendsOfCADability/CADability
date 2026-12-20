using CADability.Curve2D;
using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// What <see cref="ApproximateSamplingTests"/> left open: the number of interpolation points of
    /// <see cref="RuledSurface.MakeNurbsSurface(double)"/> when its budget does not suffice, and the approximation of 2d
    /// curves by lines and arcs (<see cref="GeneralCurve2D.Approximate"/>, <see cref="Path2D.Approximate(bool, double)"/>),
    /// which decide at fixed fractions of an interval whether it is precise enough.
    /// </summary>
    [TestClass]
    public class ApproximateBudgetTests
    {
        public TestContext TestContext { get; set; }

        // ---- RuledSurface.MakeNurbsSurface ----
        // a circle with the radius `radius` with `waves` radial waves, as a smooth spline (no multiple knots: no corners)
        private static BSpline WavyCircle(int waves, double radius, double z)
        {
            const int n = 4000;
            GeoPoint[] points = new GeoPoint[n + 1];
            for (int i = 0; i <= n; i++)
            {
                double t = (double)i / n;
                double r = radius + 0.1 * Math.Sin(2.0 * Math.PI * waves * t);
                points[i] = new GeoPoint(r * Math.Cos(2.0 * Math.PI * t), r * Math.Sin(2.0 * Math.PI * t), z);
            }
            BSpline res = BSpline.Construct();
            Assert.IsTrue(res.ThroughPoints(points, 3, false), "fixture");
            return res;
        }
        // `segments` splines in a row from x = 0 to 10, each one with `waves` sine waves, connected with corners
        private static GeoObject.Path WavyPath(int segments, int waves, double z)
        {
            ICurve[] curves = new ICurve[segments];
            double w = 10.0 / segments;
            for (int i = 0; i < segments; i++)
            {
                const int n = 1000;
                GeoPoint[] points = new GeoPoint[n + 1];
                for (int j = 0; j <= n; j++)
                {
                    double t = (double)j / n;
                    points[j] = new GeoPoint(i * w + w * t, 0.02 * Math.Sin(Math.PI * waves * t), z);
                }
                BSpline bsp = BSpline.Construct();
                Assert.IsTrue(bsp.ThroughPoints(points, 3, false), "fixture");
                curves[i] = bsp;
            }
            GeoObject.Path path = GeoObject.Path.Construct();
            path.Set(curves);
            Assert.AreEqual(segments, path.CurveCount, "fixture: all segments connected");
            return path;
        }
        // the largest distance between the points of the two surfaces with the same uv
        private static double MaxDeviation(ISurface expected, ISurface actual)
        {
            double max = 0.0;
            const int nu = 19997; // a prime: the positions are no interpolation points
            for (int i = 0; i <= nu; i++)
            {
                for (int j = 0; j <= 1; j++)
                {
                    GeoPoint2D uv = new GeoPoint2D((double)i / nu, j);
                    max = Math.Max(max, expected.PointAt(uv) | actual.PointAt(uv));
                }
            }
            return max;
        }

        /// <summary>
        /// A piece which needs more than the allowed number of interpolation points: the points are spread over the
        /// piece. When the intervals with the largest deviation got all the parts they asked for, the points were used up
        /// before the rest of the piece was refined, and the surface was far off there.
        /// </summary>
        [TestMethod]
        public void MakeNurbsSurfaceSpreadsALimitedNumberOfPoints()
        {
            RuledSurface ruled = new RuledSurface(WavyCircle(32, 10.0, 0.0), WavyCircle(32, 12.0, 5.0));
            NurbsSurface nurbs = ruled.MakeNurbsSurface(1e-7);
            double deviation = MaxDeviation(ruled, nurbs);
            TestContext?.WriteLine($"poles {nurbs.Poles.GetLength(0)}, deviation {deviation:G3}");
            Assert.IsTrue(nurbs.Poles.GetLength(0) <= 1064 + 2, "the limit is kept");
            Assert.IsTrue(deviation <= 1e-5, $"{deviation:G3} away from the ruled surface");
        }

        /// <summary>
        /// Several pieces (between the corners of a path) which together need more than the allowed number of points:
        /// the points are spread over the pieces. The pieces used to take from the pool in their order, so the first ones
        /// got all they asked for and the last ones only the 64 points every piece may use.
        /// </summary>
        [TestMethod]
        [DataRow(4, 12, 1e-7)]
        [DataRow(8, 12, 1e-6)]
        public void MakeNurbsSurfaceSpreadsThePointsOverThePieces(int segments, int waves, double reached)
        {
            RuledSurface ruled = new RuledSurface(WavyPath(segments, waves, 0.0), Line.TwoPoints(new GeoPoint(0, 0, 5), new GeoPoint(10, 0, 5)));
            NurbsSurface nurbs = ruled.MakeNurbsSurface(1e-8);
            double deviation = MaxDeviation(ruled, nurbs);
            TestContext?.WriteLine($"{segments} segments: poles {nurbs.Poles.GetLength(0)}, deviation {deviation:G3}");
            Assert.IsTrue(nurbs.Poles.GetLength(0) <= 1000 + 64 * segments + 2, "the limit is kept");
            Assert.IsTrue(deviation <= reached, $"{deviation:G3} away from the ruled surface");
        }

        // ---- approximation of 2d curves by lines and arcs ----
        /// <summary>
        /// A 2d curve given by a function, which knows nothing about itself: the triangulation starts with the parameters
        /// 0, 1/4, 1/2, 3/4 and 1 of <see cref="GeneralCurve2D"/>.
        /// </summary>
        private class FunctionCurve2D : GeneralCurve2D
        {
            private readonly Func<double, GeoPoint2D> point;
            public FunctionCurve2D(Func<double, GeoPoint2D> point) { this.point = point; }
            public override GeoPoint2D PointAt(double position) => point(position);
            public override GeoVector2D DirectionAt(double position)
            {
                const double h = 1e-6;
                double a = Math.Max(0.0, position - h), b = Math.Min(1.0, position + h);
                return (1.0 / (b - a)) * (point(b) - point(a));
            }
            public override GeoPoint2D StartPoint { get => point(0.0); set => throw new NotImplementedException(); }
            public override GeoPoint2D EndPoint { get => point(1.0); set => throw new NotImplementedException(); }
            public override ICurve2D Clone() => new FunctionCurve2D(point);
            public override void Copy(ICurve2D toCopyFrom) => throw new NotImplementedException();
            public override void Reverse() => throw new NotImplementedException();
        }

        private static Func<double, GeoPoint2D> Function(string name)
        {
            double w = 2.0 * Math.PI;
            switch (name)
            {
                case "sine4": return t => new GeoPoint2D(10.0 * t, Math.Sin(w * 4 * t));
                case "sine16": return t => new GeoPoint2D(10.0 * t, Math.Sin(w * 16 * t));
                case "sine32": return t => new GeoPoint2D(10.0 * t, Math.Sin(w * 32 * t));
                // all points at multiples of 1/32 are crests with the same tangent
                case "cosine16": return t => new GeoPoint2D(10.0 * t, Math.Cos(w * 16 * t));
                case "cosine32": return t => new GeoPoint2D(10.0 * t, Math.Cos(w * 32 * t));
                case "cosine64": return t => new GeoPoint2D(10.0 * t, Math.Cos(w * 64 * t));
                case "squaredSine16": return t => new GeoPoint2D(10.0 * t, Math.Sin(w * 16 * t) * Math.Sin(w * 16 * t));
                // the curvature grows along the curve: no arc fits a part of it
                case "spiral": return t => new GeoPoint2D((1.0 + 9.0 * t) * Math.Cos(w * 2 * t), (1.0 + 9.0 * t) * Math.Sin(w * 2 * t));
                case "parabola": return t => new GeoPoint2D(10.0 * t, 4.0 * t * t);
                case "exponential": return t => new GeoPoint2D(10.0 * t, Math.Exp(3.0 * t));
                // the parameter does not run with the length
                case "uneven": return t => new GeoPoint2D(10.0 * t * t * t, Math.Sin(3.0 * t * t * t));
                case "sCurve": return t => new GeoPoint2D(10.0 * t, 4.0 * t * t * (3.0 - 2.0 * t));
                // a corner rounded with a radius below the precision (a hyperbola), in the middle of the first interval
                // of the triangulation; turning to the left and to the right
                case "cornerLeft": return t => new GeoPoint2D(8.0 * t - 1.0, Math.Sqrt((8.0 * t - 1.0) * (8.0 * t - 1.0) + 2.5e-7));
                case "cornerRight": return t => new GeoPoint2D(8.0 * t - 1.0, -Math.Sqrt((8.0 * t - 1.0) * (8.0 * t - 1.0) + 2.5e-7));
                default: throw new ArgumentException(name);
            }
        }

        private static ICurve2D Curve2D(string name)
        {
            if (name.StartsWith("spline:")) return BSpline2D.Approximate(Function(name.Substring(7)), 1e-9);
            if (name.StartsWith("path2:"))
            {   // two curves of this shape in a row
                Func<double, GeoPoint2D> f = Function(name.Substring(6));
                GeoVector2D offset = f(1.0) - f(0.0);
                return new Path2D(new ICurve2D[] { new FunctionCurve2D(f), new FunctionCurve2D(t => f(t) + offset) }, true);
            }
            if (name.StartsWith("splinePath2:"))
            {
                Func<double, GeoPoint2D> f = Function(name.Substring(12));
                GeoVector2D offset = f(1.0) - f(0.0);
                return new Path2D(new ICurve2D[] { BSpline2D.Approximate(f, 1e-9), BSpline2D.Approximate(t => f(t) + offset, 1e-9) }, true);
            }
            switch (name)
            {
                case "ellipse": return new Ellipse2D(new GeoPoint2D(1.0, 2.0), new GeoVector2D(10.0, 0.0), new GeoVector2D(0.0, 3.0));
                case "flatEllipse": return new Ellipse2D(new GeoPoint2D(1.0, 2.0), new GeoVector2D(10.0, 0.0), new GeoVector2D(0.0, 0.5));
                case "ellipseArc": return EllipseArc2D.Create(new GeoPoint2D(1.0, 2.0), new GeoVector2D(10.0, 0.0), new GeoVector2D(0.0, 3.0), new GeoPoint2D(11.0, 2.0), new GeoPoint2D(1.0, 5.0), true);
                case "circle": return new Circle2D(new GeoPoint2D(1.0, 2.0), 10.0);
                case "sineCurve": return new SineCurve2D(0.3, 9.0, ModOp2D.Scale(1.0, 2.0));
                default: return new FunctionCurve2D(Function(name));
            }
        }

        /// <summary>
        /// The largest distance of the points of <paramref name="curve"/> from <paramref name="approximation"/>, at
        /// positions which are no simple fractions.
        /// </summary>
        private static double MaxDeviation(ICurve2D curve, ICurve2D approximation)
        {
            const int n = 4000; // 60 positions in each of 64 waves
            double res = 0.0;
            for (int i = 0; i < n; i++)
            {
                double t = (i + 1.0 / Math.E) / n;
                res = Math.Max(res, approximation.MinDistance(curve.PointAt(t)));
            }
            return res;
        }
        private static int Segments(ICurve2D approximation)
        {
            if (approximation is Path2D path) return path.SubCurvesCount;
            if (approximation is Polyline2D polyline) return polyline.VertexCount - 1;
            return 1;
        }

        /// <summary>
        /// The approximation by lines, or by lines and arcs, is within the precision.
        /// </summary>
        [TestMethod]
        // curves which repeat with a period that the positions looked at divide
        [DataRow("sine16", 1e-3)]
        [DataRow("sine32", 1e-3)]
        [DataRow("cosine16", 1e-3)]
        [DataRow("cosine32", 1e-3)]
        [DataRow("cosine64", 1e-3)]
        [DataRow("squaredSine16", 1e-3)]
        [DataRow("path2:sine16", 1e-3)]
        [DataRow("path2:sine32", 1e-3)]
        [DataRow("path2:cosine16", 1e-3)]
        [DataRow("path2:squaredSine16", 1e-3)]
        [DataRow("spline:sine16", 1e-3)]
        [DataRow("spline:cosine32", 1e-3)]
        // ordinary curves
        [DataRow("sine4", 1e-3)]
        [DataRow("spiral", 1e-3)]
        [DataRow("spiral", 1e-5)]
        [DataRow("parabola", 1e-3)]
        [DataRow("exponential", 1e-3)]
        [DataRow("exponential", 1e-5)]
        [DataRow("uneven", 1e-3)]
        [DataRow("sCurve", 1e-3)]
        [DataRow("cornerLeft", 1e-3)]
        [DataRow("cornerRight", 1e-3)]
        [DataRow("spline:sine4", 1e-3)]
        [DataRow("spline:spiral", 1e-3)]
        [DataRow("spline:exponential", 1e-4)]
        [DataRow("spline:uneven", 1e-3)]
        [DataRow("spline:sCurve", 1e-3)]
        [DataRow("path2:spiral", 1e-3)]
        [DataRow("path2:sCurve", 1e-3)]
        [DataRow("splinePath2:sCurve", 1e-3)]
        [DataRow("ellipse", 1e-3)]
        [DataRow("ellipse", 1e-5)]
        [DataRow("flatEllipse", 1e-3)]
        [DataRow("ellipseArc", 1e-3)]
        [DataRow("circle", 1e-3)]
        [DataRow("sineCurve", 1e-3)]
        public void LinesAndArcsMeetThePrecision(string name, double precision)
        {
            List<string> failures = new List<string>();
            foreach (bool linesOnly in new bool[] { true, false })
            {
                ICurve2D curve = Curve2D(name);
                ICurve2D approximation = curve.Approximate(linesOnly, precision);
                double deviation = MaxDeviation(curve, approximation);
                string what = linesOnly ? "lines" : "arcs";
                TestContext?.WriteLine($"MEASURE {name} {precision:G1} {what}: segments {Segments(approximation)}, deviation {deviation:G3}");
                if (deviation > precision * 1.0001) failures.Add($"{what}: {Segments(approximation)} segments are {deviation:G3} away from the curve");
            }
            Assert.AreEqual(0, failures.Count, name + ", " + string.Join("; ", failures));
        }
    }
}
