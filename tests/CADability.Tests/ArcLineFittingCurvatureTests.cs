using System;
using CADability.Curve2D;

namespace CADability.Tests
{
    /// <summary>
    /// <c>ArcLineFitting2D</c> with the option "kruemmung" makes each biarc from the ratio of the curvatures at the ends
    /// of the piece it fits. It took the curvatures from <c>TryPointDeriv2At</c> without looking at the return value. For
    /// a <c>Path2D</c> (false, null vectors) the curvatures were 0/0, for a <c>Polyline2D</c> 0, and the ratio NaN: no
    /// biarc was ever accepted, and the curve was split until an arc and a line fitted each piece. The result kept the
    /// precision, but had almost twice as many segments, short lines between the arcs.
    /// </summary>
    [TestClass]
    public class ArcLineFittingCurvatureTests
    {
        private const double maxError = 1e-3;

        /// <summary>A curve which does not know its second derivative, as the base class of the 2d curves returns it.</summary>
        private class NoSecondDerivative : BSpline2D
        {
            public NoSecondDerivative(GeoPoint2D[] throughPoints) : base(throughPoints, 3, false) { }
            public override bool TryPointDeriv2At(double position, out GeoPoint2D point, out GeoVector2D deriv1, out GeoVector2D deriv2)
            {
                point = PointAt(position);
                deriv1 = DirectionAt(position);
                deriv2 = GeoVector2D.NullVector;
                return false;
            }
        }

        private static GeoPoint2D[] Through => new GeoPoint2D[] { new GeoPoint2D(0, 0), new GeoPoint2D(1, 2), new GeoPoint2D(3, 3), new GeoPoint2D(6, 2), new GeoPoint2D(7, -1) };

        private static ICurve2D MakeCurve(string name)
        {
            switch (name)
            {
                case "spline": return new BSpline2D(Through, 3, false);
                case "path of spline": return new Path2D(new ICurve2D[] { new BSpline2D(Through, 3, false) });
                case "spline without second derivative": return new NoSecondDerivative(Through);
                case "polyline": // on half an ellipse
                    GeoPoint2D[] vertices = new GeoPoint2D[40];
                    for (int i = 0; i < vertices.Length; i++) vertices[i] = new GeoPoint2D(4 * Math.Cos(i * Math.PI / 39), Math.Sin(i * Math.PI / 39));
                    return new Polyline2D(vertices);
                default: throw new ArgumentException(name);
            }
        }

        private static Path2D Fit(ICurve2D curve, bool byCurvature)
        {
            Path2D approx = new ArcLineFitting2D(curve, maxError, byCurvature, true, 20).Approx;
            for (int i = 0; i <= 1000; i++)
            {
                double d = approx.MinDistance(curve.PointAt(i / 1000.0));
                Assert.IsTrue(d <= maxError * 1.01, $"the approximation is {d} away from the curve at {i / 1000.0}");
            }
            return approx;
        }

        /// <summary>
        /// A path of a single curve has the points and derivatives of that curve, so it is fitted with the same arcs.
        /// Where no curvature is available, or no ratio of curvatures exists, the fit is that without the option.
        /// </summary>
        [TestMethod]
        [DataRow("path of spline", "spline", true)]
        [DataRow("spline without second derivative", "spline", false)]
        [DataRow("polyline", "polyline", false)]
        public void FittingByCurvatureNeedsTheCurvature(string name, string reference, bool referenceByCurvature)
        {
            Path2D expected = Fit(MakeCurve(reference), referenceByCurvature);
            Path2D approx = Fit(MakeCurve(name), true);
            Assert.AreEqual(expected.SubCurvesCount, approx.SubCurvesCount, "number of arcs and lines");
            Assert.AreEqual(expected.Length, approx.Length, 1e-9, "length of the approximation");
        }
    }
}
