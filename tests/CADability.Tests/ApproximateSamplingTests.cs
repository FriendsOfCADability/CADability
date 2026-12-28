using CADability.Curve2D;
using CADability.GeoObject;
using System;

namespace CADability.Tests
{
    /// <summary>
    /// <see cref="BSpline.Approximate(Func{double, GeoPoint}, double, double, double, int)"/>,
    /// <see cref="BSpline2D.Approximate(Func{double, GeoPoint2D}, double, double, double, int)"/>,
    /// <see cref="ISurfaceImpl.Approximate"/> and <see cref="OffsetSurface.Approximate"/> interpolate at a grid of
    /// parameters, which starts with 8 intervals, and refine it where the deviation between the grid parameters is too
    /// large. The deviation used to be checked at simple fractions of the intervals only (the quarter points for the
    /// curves, the middles for the surfaces), i.e. at multiples of 1/32 or 1/16 of the parameter range. A curve or surface
    /// which repeats with a period that divides this grid (sixteen full waves over the range) is on the first, far too
    /// coarse spline at all of these positions: the methods returned a line or a plane and reported it as precise.
    /// </summary>
    [TestClass]
    public class ApproximateSamplingTests
    {
        public TestContext TestContext { get; set; }

        // ---- curves, all with the parameter 0...1 ----
        // `waves` full sine waves with the amplitude 1 over a length of 10
        private static Func<double, GeoPoint> Sine(int waves) => t => new GeoPoint(10.0 * t, Math.Sin(2.0 * Math.PI * waves * t), 0.0);
        // a wave in two directions: a helix around the x axis with `turns` turns
        private static Func<double, GeoPoint> Helix(int turns) => t => new GeoPoint(10.0 * t, Math.Cos(2.0 * Math.PI * turns * t), Math.Sin(2.0 * Math.PI * turns * t));
        // a circle with the radius 10 with `waves` radial waves, a closed curve
        private static Func<double, GeoPoint> WavyCircle(int waves) => t =>
        {
            double r = 10.0 + Math.Sin(2.0 * Math.PI * waves * t);
            return new GeoPoint(r * Math.Cos(2.0 * Math.PI * t), r * Math.Sin(2.0 * Math.PI * t), 0.0);
        };
        // waves only in the squared amplitude: at all multiples of 1/32 on the line, in between always on the same side
        private static Func<double, GeoPoint> SquaredSine(int waves) => t =>
        {
            double s = Math.Sin(2.0 * Math.PI * waves * t);
            return new GeoPoint(10.0 * t, s * s, 0.0);
        };

        private static Func<double, GeoPoint> Curve(string name)
        {
            switch (name)
            {
                case "sine4": return Sine(4);
                case "sine8": return Sine(8);
                case "sine16": return Sine(16);
                case "sine32": return Sine(32);
                case "sine48": return Sine(48);
                case "helix16": return Helix(16);
                case "helix32": return Helix(32);
                case "wavyCircle16": return WavyCircle(16);
                case "wavyCircle32": return WavyCircle(32);
                case "squaredSine8": return SquaredSine(8);
                case "squaredSine16": return SquaredSine(16);
                default: throw new ArgumentException(name);
            }
        }

        /// <summary>
        /// The largest distance of the points of <paramref name="curve"/> from the spline, measured at 20000 positions
        /// which are no simple fractions. It is the geometric distance, which the precision of the methods bounds:
        /// <paramref name="distance"/> returns the distance of a point from the spline near a normalized position.
        /// </summary>
        private static double MaxDeviation<P>(Func<double, P> curve, Func<P, double, double> distance)
        {
            const int n = 20000;
            double res = 0.0;
            for (int i = 0; i < n; i++)
            {
                double t = (i + 1.0 / Math.E) / n;
                res = Math.Max(res, distance(curve(t), t));
            }
            return res;
        }
        // the distance of p from the spline: the foot point by a Newton iteration starting at the normalized position t
        private static double Distance(ICurve spline, GeoPoint p, double t)
        {
            double d = spline.PointAt(t) | p;
            for (int i = 0; i < 20; i++)
            {
                GeoVector dir = spline.DirectionAt(t);
                double delta = -(dir * (spline.PointAt(t) - p)) / (dir * dir);
                t = Math.Max(0.0, Math.Min(1.0, t + delta));
                d = Math.Min(d, spline.PointAt(t) | p);
                if (Math.Abs(delta) < 1e-15) break;
            }
            return d;
        }
        private static double Distance(ICurve2D spline, GeoPoint2D p, double t)
        {
            double d = spline.PointAt(t) | p;
            for (int i = 0; i < 20; i++)
            {
                GeoVector2D dir = spline.DirectionAt(t);
                double delta = -(dir * (spline.PointAt(t) - p)) / (dir * dir);
                t = Math.Max(0.0, Math.Min(1.0, t + delta));
                d = Math.Min(d, spline.PointAt(t) | p);
                if (Math.Abs(delta) < 1e-15) break;
            }
            return d;
        }

        // 1e-6 where 1000 points suffice for it, 1e-4 for the curves with more waves
        [TestMethod]
        [DataRow("sine4", 1e-6)]
        [DataRow("sine8", 1e-6)]
        [DataRow("sine16", 1e-6)]
        [DataRow("sine32", 1e-4)]
        [DataRow("sine48", 1e-4)]
        [DataRow("helix16", 1e-6)]
        [DataRow("helix32", 1e-4)]
        [DataRow("wavyCircle16", 1e-6)]
        [DataRow("wavyCircle32", 1e-4)]
        [DataRow("squaredSine8", 1e-6)]
        [DataRow("squaredSine16", 1e-4)]
        public void Approximate3dOfAPeriodicCurveMeetsThePrecision(string name, double precision)
        {
            Func<double, GeoPoint> curve = Curve(name);
            int evaluations = 0;
            BSpline bsp = BSpline.Approximate(t => { evaluations++; return curve(t); }, precision);
            Assert.IsNotNull(bsp);
            double deviation = MaxDeviation(curve, (p, t) => Distance(bsp, p, t));
            TestContext?.WriteLine($"{name}: poles {bsp.PoleCount}, curve evaluations {evaluations}, deviation {deviation:G3}");
            Assert.IsTrue(deviation <= precision, $"{name}: the spline with {bsp.PoleCount} poles is {deviation:G3} away from the curve");
            Assert.IsTrue(bsp.PoleCount < 1000, "the maximum number of points must not be reached");
        }

        [TestMethod]
        [DataRow("sine4", 1e-6)]
        [DataRow("sine8", 1e-6)]
        [DataRow("sine16", 1e-6)]
        [DataRow("sine32", 1e-4)]
        [DataRow("sine48", 1e-4)]
        [DataRow("wavyCircle16", 1e-6)]
        [DataRow("wavyCircle32", 1e-4)]
        [DataRow("squaredSine8", 1e-6)]
        [DataRow("squaredSine16", 1e-4)]
        public void Approximate2dOfAPeriodicCurveMeetsThePrecision(string name, double precision)
        {
            Func<double, GeoPoint> curve3d = Curve(name);
            Func<double, GeoPoint2D> curve = t => curve3d(t).To2D();
            int evaluations = 0;
            BSpline2D bsp = BSpline2D.Approximate(t => { evaluations++; return curve(t); }, precision);
            Assert.IsNotNull(bsp);
            double deviation = MaxDeviation(curve, (p, t) => Distance(bsp, p, t));
            TestContext?.WriteLine($"{name}: poles {bsp.Poles.Length}, curve evaluations {evaluations}, deviation {deviation:G3}");
            Assert.IsTrue(deviation <= precision, $"{name}: the spline with {bsp.Poles.Length} poles is {deviation:G3} away from the curve");
            Assert.IsTrue(bsp.Poles.Length < 1000, "the maximum number of points must not be reached");
        }

        /// <summary>
        /// The default precision (0.0) is a fraction of the extent of the curve. The extent must not be taken from the
        /// first interpolation points alone: those of a sine curve with sixteen waves are on a line.
        /// </summary>
        [TestMethod]
        public void ApproximateWithTheDefaultPrecisionSeesThePeriodicCurve()
        {
            Func<double, GeoPoint> curve = Sine(16);
            BSpline bsp = BSpline.Approximate(curve);
            double deviation = MaxDeviation(curve, (p, t) => Distance(bsp, p, t));
            TestContext?.WriteLine($"3d: poles {bsp.PoleCount}, deviation {deviation:G3}");
            Assert.IsTrue(deviation <= 1e-4, $"3d: {deviation:G3} away from the curve"); // 1e-6 of the extent is about 1e-5
            BSpline2D bsp2d = BSpline2D.Approximate(t => curve(t).To2D(), 0.0);
            deviation = MaxDeviation(t => curve(t).To2D(), (p, t) => Distance(bsp2d, p, t));
            TestContext?.WriteLine($"2d: poles {bsp2d.Poles.Length}, deviation {deviation:G3}");
            Assert.IsTrue(deviation <= 1e-4, $"2d: {deviation:G3} away from the curve");
        }

        /// <summary>
        /// A curve which needs more than the allowed number of points: the points are spread over the curve. When the
        /// intervals with the largest deviation got all the parts they asked for, the points were used up before the
        /// rest of the curve was looked at, and the result was far off there (0.03 for this curve).
        /// </summary>
        [TestMethod]
        public void ApproximateSpreadsALimitedNumberOfPoints()
        {
            Func<double, GeoPoint> curve = WavyCircle(32);
            BSpline bsp = BSpline.Approximate(curve, 1e-6);
            double deviation = MaxDeviation(curve, (p, t) => Distance(bsp, p, t));
            TestContext?.WriteLine($"3d: poles {bsp.PoleCount}, deviation {deviation:G3}");
            Assert.IsTrue(bsp.PoleCount <= 1000);
            Assert.IsTrue(deviation <= 1e-4, $"3d: {deviation:G3} away from the curve");
            BSpline2D bsp2d = BSpline2D.Approximate(t => curve(t).To2D(), 1e-6);
            deviation = MaxDeviation(t => curve(t).To2D(), (p, t) => Distance(bsp2d, p, t));
            TestContext?.WriteLine($"2d: poles {bsp2d.Poles.Length}, deviation {deviation:G3}");
            Assert.IsTrue(bsp2d.Poles.Length <= 1000);
            Assert.IsTrue(deviation <= 1e-4, $"2d: {deviation:G3} away from the curve");
        }

        // ---- surfaces ----
        /// <summary>
        /// The surface (u, v, height(u, v)), with the derivatives of the height taken numerically: all that
        /// <see cref="ISurfaceImpl.Approximate"/> and an <see cref="OffsetSurface"/> of it need.
        /// </summary>
        private class HeightField : ISurfaceImpl
        {
            private readonly Func<double, double, double> height;
            public int Evaluations;
            public HeightField(Func<double, double, double> height) { this.height = height; }
            public override GeoPoint PointAt(GeoPoint2D uv)
            {
                Evaluations++;
                return new GeoPoint(uv.x, uv.y, height(uv.x, uv.y));
            }
            public override GeoVector UDirection(GeoPoint2D uv) => new GeoVector(1.0, 0.0, (height(uv.x + 1e-6, uv.y) - height(uv.x - 1e-6, uv.y)) / 2e-6);
            public override GeoVector VDirection(GeoPoint2D uv) => new GeoVector(0.0, 1.0, (height(uv.x, uv.y + 1e-6) - height(uv.x, uv.y - 1e-6)) / 2e-6);
            public override ISurface Clone() => new HeightField(height);
            public override ICurve FixedU(double u, double vmin, double vmax) => throw new NotImplementedException();
            public override ICurve FixedV(double v, double umin, double umax) => throw new NotImplementedException();
            public override ISurface GetModified(ModOp m) => throw new NotImplementedException();
            public override CADability.UserInterface.IPropertyEntry GetPropertyEntry(IFrame frame) => throw new NotImplementedException();
        }

        private static Func<double, double, double> Height(string name)
        {
            double w = 2.0 * Math.PI;
            switch (name)
            {
                case "wavesU8": return (u, v) => 0.1 * Math.Sin(w * 8 * u);
                case "wavesV8": return (u, v) => 0.1 * Math.Sin(w * 8 * v);
                case "wavesU16": return (u, v) => 0.1 * Math.Sin(w * 16 * u);
                case "eggBox4": return (u, v) => 0.1 * Math.Sin(w * 4 * u) * Math.Sin(w * 4 * v); // zero on all grid lines
                case "eggBox8": return (u, v) => 0.1 * Math.Sin(w * 8 * u) * Math.Sin(w * 8 * v); // zero in the middles of the cells as well
                case "eggBox16": return (u, v) => 0.1 * Math.Sin(w * 16 * u) * Math.Sin(w * 16 * v);
                case "diagonal8": return (u, v) => 0.1 * Math.Sin(w * 8 * (u + v));
                case "sumOfWaves8": return (u, v) => 0.1 * (Math.Sin(w * 8 * u) + Math.Sin(w * 8 * v));
                default: throw new ArgumentException(name);
            }
        }

        /// <summary>
        /// The largest distance of the points of both surfaces with the same uv (the NURBS surface has the uv system of
        /// the surface it approximates), at 300 x 300 positions which are no simple fractions.
        /// </summary>
        private static double MaxDeviation(ISurface surface, NurbsSurface approximation, double umin, double umax, double vmin, double vmax)
        {
            const int n = 300;
            double res = 0.0;
            for (int i = 0; i < n; i++)
            {
                double u = umin + (i + 1.0 / Math.E) / n * (umax - umin);
                for (int j = 0; j < n; j++)
                {
                    GeoPoint2D uv = new GeoPoint2D(u, vmin + (j + 1.0 / Math.PI) / n * (vmax - vmin));
                    res = Math.Max(res, surface.PointAt(uv) | approximation.PointAt(uv));
                }
            }
            return res;
        }

        // 1e-4 for the surfaces with more waves than 400 intervals per direction can follow at 1e-6, 1e-5 to save time
        [TestMethod]
        [DataRow("wavesU8", 1e-6)]
        [DataRow("wavesV8", 1e-6)]
        [DataRow("wavesU16", 1e-4)]
        [DataRow("eggBox4", 1e-6)]
        [DataRow("eggBox8", 1e-5)]
        [DataRow("eggBox16", 1e-4)]
        [DataRow("diagonal8", 1e-5)]
        [DataRow("sumOfWaves8", 1e-5)]
        public void ApproximateOfAPeriodicSurfaceMeetsThePrecision(string name, double precision)
        {
            HeightField surface = new HeightField(Height(name));
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            NurbsSurface ns = surface.Approximate(0.0, 1.0, 0.0, 1.0, precision);
            sw.Stop();
            Assert.IsNotNull(ns);
            int evaluations = surface.Evaluations;
            double deviation = MaxDeviation(surface, ns, 0.0, 1.0, 0.0, 1.0);
            TestContext?.WriteLine($"{name}: poles {ns.Poles.GetLength(0)} x {ns.Poles.GetLength(1)}, surface evaluations {evaluations}, deviation {deviation:G3}, {sw.ElapsedMilliseconds} ms");
            Assert.IsTrue(deviation <= precision, $"{name}: the NURBS surface with {ns.Poles.GetLength(0)} x {ns.Poles.GetLength(1)} poles is {deviation:G3} away from the surface");
        }

        /// <summary>
        /// A surface which needs more than 400 intervals in one direction and only a few in the other one gets them (it used to
        /// stop at 400 per direction, with a deviation of 1.2e-6 here).
        /// </summary>
        [TestMethod]
        public void ApproximateMayUseMoreIntervalsWhenTheOtherDirectionNeedsFew()
        {
            HeightField surface = new HeightField(Height("wavesU16"));
            NurbsSurface ns = surface.Approximate(0.0, 1.0, 0.0, 1.0, 1e-7);
            double deviation = MaxDeviation(surface, ns, 0.0, 1.0, 0.0, 1.0);
            TestContext?.WriteLine($"poles {ns.Poles.GetLength(0)} x {ns.Poles.GetLength(1)}, deviation {deviation:G3}");
            Assert.IsTrue(ns.Poles.GetLength(0) > 401, $"{ns.Poles.GetLength(0)} poles in u");
            Assert.AreEqual(9, ns.Poles.GetLength(1));
            Assert.IsTrue(deviation <= 1e-7, $"{deviation:G3} away from the surface");
        }

        /// <summary>
        /// A surface which needs more than the 400 intervals in both directions: the grid is refined as far as allowed
        /// (it used to be returned as it was before the step which would have exceeded the limit).
        /// </summary>
        [TestMethod]
        public void ApproximateUsesTheAllowedIntervals()
        {
            HeightField surface = new HeightField(Height("eggBox16"));
            NurbsSurface ns = surface.Approximate(0.0, 1.0, 0.0, 1.0, 1e-8);
            double deviation = MaxDeviation(surface, ns, 0.0, 1.0, 0.0, 1.0);
            TestContext?.WriteLine($"poles {ns.Poles.GetLength(0)} x {ns.Poles.GetLength(1)}, deviation {deviation:G3}");
            Assert.AreEqual(401, ns.Poles.GetLength(0));
            Assert.AreEqual(401, ns.Poles.GetLength(1));
            Assert.IsTrue(deviation <= 1e-5, $"{deviation:G3} away from the surface");
        }

        [TestMethod]
        [DataRow("wavesU8", 1e-6)]
        [DataRow("wavesV8", 1e-6)]
        [DataRow("eggBox4", 1e-6)]
        [DataRow("eggBox8", 1e-5)]
        [DataRow("diagonal8", 1e-5)]
        public void ApproximateOfAPeriodicOffsetSurfaceMeetsThePrecision(string name, double precision)
        {
            // waves of the height 0.1 * amplitude scale: flat enough for an offset of 0.001 without self intersection
            Func<double, double, double> height = Height(name);
            OffsetSurface surface = new OffsetSurface(new HeightField((u, v) => 0.1 * height(u, v)), 0.001, new BoundingRect(0.0, 0.0, 1.0, 1.0));
            NurbsSurface ns = surface.Approximate(0.0, 1.0, 0.0, 1.0, precision);
            Assert.IsNotNull(ns);
            double deviation = MaxDeviation(surface, ns, 0.0, 1.0, 0.0, 1.0);
            TestContext?.WriteLine($"{name}: poles {ns.Poles.GetLength(0)} x {ns.Poles.GetLength(1)}, deviation {deviation:G3}");
            Assert.IsTrue(deviation <= precision, $"{name}: the NURBS surface with {ns.Poles.GetLength(0)} x {ns.Poles.GetLength(1)} poles is {deviation:G3} away from the surface");
        }
    }
}
