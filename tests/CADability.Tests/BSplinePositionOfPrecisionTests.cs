using CADability.GeoObject;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;

namespace CADability.Tests
{
    /// <summary>
    /// <see cref="ICurve.PositionOf(GeoPoint)"/> of a spline (and of every curve that finds the position with its hull
    /// of tetrahedra) stopped as soon as the point of the curve was closer to the given point than
    /// <see cref="Precision.eps"/>: a point on the curve came back up to 1e-6 away from itself, whatever the size of
    /// the curve, and on a curve of a hundredth of a unit the result was a first guess. A point on the convex side of a
    /// tight bend, farther away than the radius of curvature, got an end of a piece of the hull instead of its foot.
    /// </summary>
    [TestClass]
    public class BSplinePositionOfPrecisionTests
    {
        private static GeoPoint WavyPoint(string shape, double t)
        {
            switch (shape)
            {
                case "sine": return new GeoPoint(10 * t, Math.Sin(4 * Math.PI * t), 0);
                case "sine3d": return new GeoPoint(10 * t, Math.Sin(4 * Math.PI * t), 0.5 * Math.Cos(6 * Math.PI * t));
                case "helix": return new GeoPoint(3 * Math.Cos(6 * Math.PI * t), 3 * Math.Sin(6 * Math.PI * t), 4 * t + 0.3 * Math.Sin(20 * t));
                case "bigsine": return new GeoPoint(1000 * t, 100 * Math.Sin(6 * Math.PI * t), 50 * t * t);
                case "smallsine": return new GeoPoint(0.01 * t, 0.001 * Math.Sin(4 * Math.PI * t), 0.001 * t);
                case "closed": return new GeoPoint((5 + Math.Cos(10 * Math.PI * t)) * Math.Cos(2 * Math.PI * t), (5 + Math.Cos(10 * Math.PI * t)) * Math.Sin(2 * Math.PI * t), Math.Sin(6 * Math.PI * t));
                default: throw new ArgumentException(shape);
            }
        }

        private static ICurve Wavy(string shape, int degree, int count)
        {
            if (shape == "rational")
            {   // a wavy polygon of poles with weights that differ
                GeoPoint[] poles = new GeoPoint[count];
                double[] weights = new double[count];
                for (int i = 0; i < count; i++)
                {
                    double t = i / (double)(count - 1);
                    poles[i] = new GeoPoint(10 * t, Math.Sin(4 * Math.PI * t), Math.Cos(3 * Math.PI * t));
                    weights[i] = 1.0 + 0.5 * Math.Sin(5.0 * i);
                }
                double[] knots = new double[count - degree + 1];
                int[] multiplicities = new int[knots.Length];
                for (int i = 0; i < knots.Length; i++)
                {
                    knots[i] = 3.0 * i; // not from 0 to 1
                    multiplicities[i] = (i == 0 || i == knots.Length - 1) ? degree + 1 : 1;
                }
                BSpline rational = BSpline.Construct();
                Assert.IsTrue(rational.SetData(degree, poles, weights, knots, multiplicities, false));
                return rational;
            }
            bool closed = shape == "closed";
            GeoPoint[] pts = new GeoPoint[closed ? count - 1 : count];
            for (int i = 0; i < pts.Length; i++) pts[i] = WavyPoint(shape, i / (double)(count - 1));
            BSpline res = BSpline.Construct();
            Assert.IsTrue(res.ThroughPoints(pts, degree, closed));
            return res;
        }

        /// <summary>
        /// The position of the point of the curve closest to <paramref name="p"/>, independent of PositionOf: the
        /// closest of many points of the curve, then the root of (c(u)-p)*c'(u) between its neighbours by bisection.
        /// </summary>
        private static double TrueFoot(ICurve curve, GeoPoint p)
        {
            const int n = 4000;
            double best = double.MaxValue;
            int bi = 0;
            for (int i = 0; i <= n; i++)
            {
                double d = curve.PointAt(i / (double)n) | p;
                if (d < best) { best = d; bi = i; }
            }
            double a = Math.Max(0, (bi - 1) / (double)n), b = Math.Min(1, (bi + 1) / (double)n);
            Func<double, double> f = u => (curve.PointAt(u) - p) * curve.DirectionAt(u);
            if (f(a) > 0) return a; // the start is the closest point
            if (f(b) < 0) return b;
            for (int i = 0; i < 200; i++)
            {
                double m = (a + b) / 2;
                if (m == a || m == b) break;
                if (f(m) < 0) a = m; else b = m;
            }
            return (a + b) / 2;
        }

        private static double Size(ICurve curve) => (curve as IGeoObject).GetExtent(0.0).Size;

        [TestMethod]
        [DataRow("sine", 2, 12)]
        [DataRow("sine", 3, 30)]
        [DataRow("sine", 5, 100)]
        [DataRow("sine3d", 3, 12)]
        [DataRow("sine3d", 5, 30)]
        [DataRow("helix", 2, 30)]
        [DataRow("helix", 3, 100)]
        [DataRow("bigsine", 3, 30)]
        [DataRow("bigsine", 5, 12)]
        [DataRow("smallsine", 3, 12)]
        [DataRow("smallsine", 5, 100)]
        [DataRow("closed", 3, 40)]
        [DataRow("rational", 3, 14)]
        [DataRow("rational", 4, 25)]
        public void PointOnTheCurveMapsBackToItsPosition(string shape, int degree, int count)
        {
            ICurve curve = Wavy(shape, degree, count);
            double size = Size(curve);
            Random rnd = new Random(7);
            for (int i = 0; i <= 300; i++)
            {
                double u = i == 0 ? 0.0 : i == 300 ? 1.0 : rnd.NextDouble();
                GeoPoint p = curve.PointAt(u);
                double pos = curve.PositionOf(p);
                Assert.IsTrue((curve.PointAt(pos) | p) < 1e-12 * size, $"the point at {u:r} came back {(curve.PointAt(pos) | p) / size:e2} of the size away, at {pos:r}");
                // the closed curve has the same point at 0 and at 1
                if (!(curve.IsClosed && (i == 0 || i == 300))) Assert.AreEqual(u, pos, 1e-12, "the position");
            }
        }

        [TestMethod]
        [DataRow("sine", 2, 12)]
        [DataRow("sine", 3, 30)]
        [DataRow("sine", 5, 100)]
        [DataRow("sine3d", 3, 12)]
        [DataRow("sine3d", 5, 30)]
        [DataRow("helix", 2, 30)]
        [DataRow("helix", 3, 100)]
        [DataRow("bigsine", 3, 30)]
        [DataRow("smallsine", 3, 12)]
        [DataRow("smallsine", 5, 100)]
        [DataRow("closed", 3, 40)]
        [DataRow("rational", 3, 14)]
        [DataRow("rational", 4, 25)]
        public void PointBesideTheCurveGetsItsFoot(string shape, int degree, int count)
        {
            ICurve curve = Wavy(shape, degree, count);
            double size = Size(curve);
            Random rnd = new Random(7);
            for (int i = 0; i < 300; i++)
            {
                double u = rnd.NextDouble();
                GeoVector normal = curve.DirectionAt(u) ^ new GeoVector(0.3, 0.2, 1);
                normal.Norm();
                GeoPoint q = curve.PointAt(u) + (size * 0.01 * (rnd.NextDouble() - 0.5)) * normal;
                double pos = curve.PositionOf(q);
                double foot = TrueFoot(curve, q);
                Assert.IsTrue((curve.PointAt(pos) | curve.PointAt(foot)) < 1e-12 * size, $"the foot of the point beside {u:r} is at {foot:r}, PositionOf returned {pos:r}, {(curve.PointAt(pos) | curve.PointAt(foot)) / size:e2} of the size away");
            }
        }

        /// <summary>
        /// The spline of degree 5 through twelve points of this wave has a tight bend near each end, with a radius of
        /// curvature of about 1 on a curve of the size 1250. For a point on the convex side that is farther away than
        /// this radius the foot on the tangent lies more than twice as far as the foot on the curve: the iteration
        /// swung up and returned an end of a piece of the hull, 0.05 farther away than the foot.
        /// </summary>
        [TestMethod]
        public void PointOnTheConvexSideOfATightBendGetsItsFoot()
        {
            ICurve curve = Wavy("bigsine", 5, 12);
            double size = Size(curve);
            Random rnd = new Random(7);
            for (int i = 0; i < 500; i++)
            {
                double u = rnd.NextDouble();
                GeoVector normal = curve.DirectionAt(u) ^ new GeoVector(0.3, 0.2, 1);
                normal.Norm();
                GeoPoint q = curve.PointAt(u) + (size * 0.01 * (rnd.NextDouble() - 0.5)) * normal;
                double pos = curve.PositionOf(q);
                double foot = TrueFoot(curve, q);
                Assert.IsTrue((curve.PointAt(pos) | curve.PointAt(foot)) < 1e-12 * size, $"the foot of the point beside {u:r} is at {foot:r}, PositionOf returned {pos:r}, {(curve.PointAt(pos) | q) - (curve.PointAt(foot) | q):e2} farther away");
            }
        }

        /// <summary>
        /// The second derivative of a spline, which the search for the foot uses, is the same whether its control
        /// points are kept or set up for the call, and equals the difference quotient of the first.
        /// </summary>
        [TestMethod]
        [DataRow("sine", 1, 12)]
        [DataRow("sine", 2, 12)]
        [DataRow("sine3d", 3, 12)]
        [DataRow("helix", 5, 30)]
        [DataRow("rational", 3, 14)]
        [DataRow("rational", 4, 25)]
        public void SecondDerivativeOfTheSpline(string shape, int degree, int count)
        {
            ICurve curve = Wavy(shape, degree, count);
            Random rnd = new Random(11);
            for (int i = 0; i < 50; i++)
            {
                double u = 0.01 + 0.98 * rnd.NextDouble();
                Assert.IsTrue(curve.TryPointDeriv2At(u, out GeoPoint point, out GeoVector deriv1, out GeoVector deriv2));
                Assert.IsTrue((point | curve.PointAt(u)) < 1e-12 * (1.0 + (point | GeoPoint.Origin)), "the point");
                Assert.IsTrue((deriv1 - curve.DirectionAt(u)).Length < 1e-10 * (1.0 + deriv1.Length), "the first derivative");
                const double h = 1e-6;
                GeoVector quotient = (1.0 / (2.0 * h)) * (curve.DirectionAt(u + h) - curve.DirectionAt(u - h));
                // a knot between u-h and u+h makes the quotient the mean of two different second derivatives
                if (degree > 2) Assert.IsTrue((deriv2 - quotient).Length < 1e-4 * (1.0 + deriv2.Length), $"the second derivative at {u:r}: {deriv2} and {quotient}");
            }
        }
    }
}
