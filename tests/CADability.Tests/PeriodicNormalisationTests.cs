using CADability.Curve2D;
using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// Angles and periodic parameters are brought into their range by loops like
    /// <c>while (u &lt; umin) u += period;</c>. With a value far away such a loop runs for hours, and with
    /// <c>double.MaxValue</c> (the bound of a surface asked without a domain) or infinity it never ends, because adding
    /// the period changes nothing. <see cref="Periodic"/> reduces such values in one step beforehand and leaves ordinary
    /// values untouched. Every test here has a timeout: without the reduction it does not return.
    /// </summary>
    [TestClass]
    public class PeriodicNormalisationTests
    {
        private const int Timeout = 10000;
        private const double TwoPi = 2.0 * Math.PI;
        private static readonly double w = Math.Sqrt(0.5);

        /// <summary>A NURBS sphere of radius 5: periodic in u with the period 4, v from 0 to 2.</summary>
        private static NurbsSurface NurbsSphere()
        {
            double r = 5;
            double[] x = { 0, r, r, r, 0 }, z = { -r, -r, 0, r, r }, wv = { 1, w, 1, w, 1 };
            double[] cx = { 1, 1, 0, -1, -1, -1, 0, 1, 1 };
            double[] cy = { 0, 1, 1, 1, 0, -1, -1, -1, 0 };
            double[] wu = { 1, w, 1, w, 1, w, 1, w, 1 };
            GeoPoint[,] poles = new GeoPoint[9, x.Length];
            double[,] weights = new double[9, x.Length];
            for (int i = 0; i < 9; i++)
                for (int j = 0; j < x.Length; j++)
                {
                    poles[i, j] = new GeoPoint(cx[i] * x[j], cy[i] * x[j], z[j]);
                    weights[i, j] = wu[i] * wv[j];
                }
            return new NurbsSurface(poles, weights, new double[] { 0, 1, 2, 3, 4 }, new double[] { 0, 1, 2 }, new int[] { 3, 2, 2, 2, 3 }, new[] { 3, 2, 3 }, 2, 2, true, false);
        }

        // ---- the helper ----

        [TestMethod]
        [DataRow(0.0, 0.0)]
        [DataRow(7.5, 0.0)]
        [DataRow(-7.5, 3.0)]
        [DataRow(6000.0, 0.0)] // 955 periods away: still left to the loop
        [DataRow(-6000.0, 1.0)]
        [DataRow(1e-300, 0.0)]
        [DataRow(double.NaN, 0.0)]
        public void Near_LeavesOrdinaryValuesBitForBit(double value, double reference)
        {
            Assert.AreEqual(BitConverter.DoubleToInt64Bits(value), BitConverter.DoubleToInt64Bits(Periodic.Near(value, reference, TwoPi)));
            Assert.AreEqual(BitConverter.DoubleToInt64Bits(value), BitConverter.DoubleToInt64Bits(Periodic.Closest(value, reference, TwoPi)));
            Assert.AreEqual(0L, BitConverter.DoubleToInt64Bits(Periodic.OffsetToClosest(value, reference, TwoPi)));
        }

        [TestMethod]
        [DataRow(1e7, 0.0)]
        [DataRow(-1e7, 0.0)]
        [DataRow(123456789.25, 100.0)]
        [DataRow(1e15, -3.0)]
        public void Near_ReducesFarValuesToTheSameAngle(double value, double reference)
        {
            double near = Periodic.Near(value, reference, TwoPi);
            Assert.IsTrue(Math.Abs(near - reference) <= Math.PI + 1e-9, "at most half a period from the reference");
            // the same angle: compare with the exact remainder
            double difference = Math.IEEERemainder(Math.IEEERemainder(value, TwoPi) - Math.IEEERemainder(near, TwoPi), TwoPi);
            Assert.AreEqual(0.0, difference, 1e-9);
            Assert.AreEqual(near, Periodic.Closest(value, reference, TwoPi));
            Assert.AreEqual(near - value, Periodic.OffsetToClosest(value, reference, TwoPi));
        }

        [TestMethod]
        public void Near_HugeInfiniteAndNaN()
        {
            // a huge finite value is reduced to something finite near the reference
            foreach (double huge in new[] { double.MaxValue, -double.MaxValue, 1e300, -1e200 })
            {
                double near = Periodic.Near(huge, 1.0, TwoPi);
                Assert.IsTrue(Math.Abs(near - 1.0) <= Math.PI + 1e-9, huge.ToString());
            }
            // no value near the reference is equivalent to infinity, and none can be reached near a huge reference
            Assert.IsTrue(double.IsNaN(Periodic.Near(double.PositiveInfinity, 0.0, TwoPi)));
            Assert.IsTrue(double.IsNaN(Periodic.Near(double.NegativeInfinity, 0.0, TwoPi)));
            Assert.IsTrue(double.IsNaN(Periodic.Near(0.0, double.PositiveInfinity, TwoPi)));
            Assert.IsTrue(double.IsNaN(Periodic.Near(0.0, double.MaxValue, TwoPi)));
            Assert.IsTrue(double.IsNaN(Periodic.Near(1e17 + 64, 1e17, TwoPi)), "the period is not resolved at 1e17");
            // NaN and a period that is none: unchanged
            Assert.IsTrue(double.IsNaN(Periodic.Near(double.NaN, 0.0, TwoPi)));
            Assert.AreEqual(1e300, Periodic.Near(1e300, 0.0, 0.0));
            Assert.AreEqual(1e300, Periodic.Near(1e300, 0.0, double.NaN));
            Assert.AreEqual(1e300, Periodic.Near(1e300, 0.0, -1.0));
        }

        [TestMethod]
        public void Closest_LeavesWhatTheLoopLeft()
        {
            // the loops that search the closest period never moved a value when the period is lost in the difference
            Assert.AreEqual(1.0, Periodic.Closest(1.0, double.MaxValue / 2, TwoPi));
            Assert.AreEqual(1e300, Periodic.Closest(1e300, 0.0, TwoPi));
            Assert.AreEqual(double.PositiveInfinity, Periodic.Closest(double.PositiveInfinity, 0.0, TwoPi));
            Assert.AreEqual(0.0, Periodic.OffsetToClosest(1.0, double.MaxValue / 2, TwoPi));
            Assert.AreEqual(0.0, Periodic.OffsetToClosest(double.PositiveInfinity, 0.0, TwoPi));
        }

        [TestMethod]
        public void LimitInterval_OnlyIntervalsWithoutEnd()
        {
            double min = -1.0, max = 20.0;
            Periodic.LimitInterval(ref min, ref max, TwoPi, 0.0);
            Assert.AreEqual(-1.0, min);
            Assert.AreEqual(20.0, max);
            min = -double.MaxValue; max = double.MaxValue;
            Periodic.LimitInterval(ref min, ref max, TwoPi, 0.0);
            Assert.AreEqual(0.0, min);
            Assert.AreEqual(TwoPi, max);
            min = 0.0; max = double.PositiveInfinity;
            Periodic.LimitInterval(ref min, ref max, TwoPi, 0.0);
            Assert.AreEqual(TwoPi, max);
            min = double.NaN; max = 1.0;
            Periodic.LimitInterval(ref min, ref max, TwoPi, 0.0);
            Assert.IsTrue(double.IsNaN(min));
        }

        // ---- NurbsSurface ----

        [TestMethod]
        [Timeout(Timeout)]
        public void NurbsSurface_EvaluatesFarOutOfThePeriod()
        {
            NurbsSurface sphere = NurbsSphere();
            GeoPoint2D uv = new GeoPoint2D(0.5, 1.25);
            GeoPoint2D far = new GeoPoint2D(0.5 + 4e12, 1.25); // 1e12 periods further, exactly representable
            GeoPoint2D farBelow = new GeoPoint2D(0.5 - 4e12, 1.25);
            GeoPoint p = sphere.PointAt(uv);
            Assert.IsTrue((sphere.PointAt(far) | p) < 1e-9);
            Assert.IsTrue((sphere.PointAt(farBelow) | p) < 1e-9);
            sphere.DerivativeAt(uv, out GeoPoint l0, out GeoVector du0, out GeoVector dv0);
            sphere.DerivativeAt(far, out GeoPoint l1, out GeoVector du1, out GeoVector dv1);
            Assert.IsTrue((l0 | l1) < 1e-9 && (du0 - du1).Length < 1e-9 && (dv0 - dv1).Length < 1e-9);
            Assert.IsTrue((sphere.UDirection(far) - sphere.UDirection(uv)).Length < 1e-9);
            Assert.IsTrue((sphere.VDirection(far) - sphere.VDirection(uv)).Length < 1e-9);
            Assert.IsTrue((sphere.GetNormal(far) - sphere.GetNormal(uv)).Length < 1e-9);
        }

        [TestMethod]
        [Timeout(Timeout)]
        [DataRow(double.MaxValue)]
        [DataRow(-double.MaxValue)]
        [DataRow(1e300)]
        public void NurbsSurface_HugeParameterYieldsAPointOfTheSurface(double u)
        {
            NurbsSurface sphere = NurbsSphere();
            GeoPoint p = sphere.PointAt(new GeoPoint2D(u, 1.25));
            Assert.AreEqual(5.0, p | GeoPoint.Origin, 1e-9, "a point of the sphere");
            GeoVector n = sphere.GetNormal(new GeoPoint2D(u, 1.25));
            Assert.IsFalse(double.IsNaN(n.x));
        }

        [TestMethod]
        [Timeout(Timeout)]
        public void NurbsSurface_Make3dCurveFarOutOfThePeriod()
        {
            NurbsSurface sphere = NurbsSphere();
            ICurve near = sphere.Make3dCurve(new Line2D(new GeoPoint2D(0.5, 0.25), new GeoPoint2D(0.5, 1.75)));
            ICurve far = sphere.Make3dCurve(new Line2D(new GeoPoint2D(0.5 + 4e12, 0.25), new GeoPoint2D(0.5 + 4e12, 1.75)));
            Assert.IsNotNull(far);
            Assert.IsTrue((near.StartPoint | far.StartPoint) < 1e-6);
            Assert.IsTrue((near.EndPoint | far.EndPoint) < 1e-6);
        }

        // ---- other surfaces ----

        [TestMethod]
        [Timeout(Timeout)]
        [DataRow(double.MaxValue)]
        [DataRow(-1e300)]
        [DataRow(1e13)]
        public void SurfaceOfLinearExtrusion_EvaluatesFarOutOfThePeriod(double u)
        {
            Ellipse circle = Ellipse.Construct();
            circle.SetCirclePlaneCenterRadius(Plane.XYPlane, GeoPoint.Origin, 3.0);
            SurfaceOfLinearExtrusion extrusion = new SurfaceOfLinearExtrusion(circle, GeoVector.ZAxis, 0.0, 1.0);
            Assert.IsTrue(extrusion.IsUPeriodic);
            GeoPoint p = extrusion.PointAt(new GeoPoint2D(u, 2.0));
            Assert.AreEqual(3.0, Math.Sqrt(p.x * p.x + p.y * p.y), 1e-9, "a point of the cylinder");
            extrusion.Derivative2At(new GeoPoint2D(u, 2.0), out GeoPoint location, out _, out _, out _, out _, out _);
            Assert.IsTrue((location | p) < 1e-9);
        }

        [TestMethod]
        [Timeout(Timeout)]
        public void SurfaceHelper_AdjustPeriodic()
        {
            // an ordinary value: exactly what the loop yields
            GeoPoint2D p = new GeoPoint2D(20.0, -7.0);
            SurfaceHelper.AdjustPeriodic(TwoPi, TwoPi, ref p);
            Assert.AreEqual(20.0 - TwoPi - TwoPi - TwoPi, p.x);
            Assert.AreEqual(-7.0 + TwoPi + TwoPi, p.y);
            foreach (double far in new[] { 1e13, -1e13, 1e300, double.MaxValue, -double.MaxValue })
            {
                p = new GeoPoint2D(far, -far);
                SurfaceHelper.AdjustPeriodic(TwoPi, TwoPi, ref p);
                Assert.IsTrue(p.x >= 0.0 && p.x <= TwoPi && p.y >= 0.0 && p.y <= TwoPi, far.ToString());
            }
            p = new GeoPoint2D(double.PositiveInfinity, double.NegativeInfinity);
            SurfaceHelper.AdjustPeriodic(TwoPi, TwoPi, ref p);
            Assert.IsTrue(double.IsNaN(p.x) && double.IsNaN(p.y), "infinity has no equivalent in the period");
        }

        [TestMethod]
        [Timeout(Timeout)]
        public void GetTangentCurves_WithoutDomain()
        {
            double max = double.MaxValue;
            CylindricalSurface cylinder = new CylindricalSurface(GeoPoint.Origin, 2 * GeoVector.XAxis, 2 * GeoVector.YAxis, GeoVector.ZAxis);
            SphericalSurface sphere = new SphericalSurface(GeoPoint.Origin, 2 * GeoVector.XAxis, 2 * GeoVector.YAxis, 2 * GeoVector.ZAxis);
            ToroidalSurface torus = new ToroidalSurface(GeoPoint.Origin, GeoVector.XAxis, GeoVector.YAxis, GeoVector.ZAxis, 5, 1);
            foreach (ISurface surface in new ISurface[] { cylinder, sphere, torus })
            {
                ICurve2D[] bounded = surface.GetTangentCurves(GeoVector.XAxis, 0.0, TwoPi, -1.0, 1.0);
                Assert.AreEqual(2, bounded.Length, surface.GetType().Name);
                // the whole surface has the same two outlines
                ICurve2D[] whole = surface.GetTangentCurves(GeoVector.XAxis, -max, max, -1.0, 1.0);
                Assert.AreEqual(2, whole.Length, surface.GetType().Name);
                whole = surface.GetTangentCurves(GeoVector.XAxis, double.NegativeInfinity, double.PositiveInfinity, -1.0, 1.0);
                Assert.AreEqual(2, whole.Length, surface.GetType().Name);
                // a window far away, where a period is still resolved
                ICurve2D[] far = surface.GetTangentCurves(GeoVector.XAxis, 1e12, 1e12 + TwoPi, -1.0, 1.0);
                Assert.IsTrue(far.Length >= 2 && far.Length <= 3, surface.GetType().Name);
                // and one where it is not: nothing to return, but it returns
                surface.GetTangentCurves(GeoVector.XAxis, 1e300, max, -1.0, 1.0);
            }
        }

        [TestMethod]
        [Timeout(Timeout)]
        public void GetZMinMax_WithoutDomain()
        {
            double max = double.MaxValue;
            Projection projection = new Projection(new GeoVector(1, 1, 1), GeoVector.ZAxis);
            CylindricalSurface cylinder = new CylindricalSurface(GeoPoint.Origin, 2 * GeoVector.XAxis, 2 * GeoVector.YAxis, GeoVector.ZAxis);
            ConicalSurface cone = new ConicalSurface(GeoPoint.Origin, GeoVector.XAxis, GeoVector.YAxis, GeoVector.ZAxis, Math.PI / 6);
            foreach (ISurface surface in new ISurface[] { cylinder, cone })
            {
                double zMin = double.MaxValue, zMax = double.MinValue;
                surface.GetZMinMax(projection, 0.0, TwoPi, 0.0, 1.0, ref zMin, ref zMax);
                double zMinWhole = double.MaxValue, zMaxWhole = double.MinValue;
                surface.GetZMinMax(projection, -max, max, 0.0, 1.0, ref zMinWhole, ref zMaxWhole);
                Assert.IsTrue(zMinWhole <= zMin + 1e-9 && zMaxWhole >= zMax - 1e-9, surface.GetType().Name);
                surface.GetZMinMax(projection, 1e300, max, 0.0, 1.0, ref zMinWhole, ref zMaxWhole);
            }
        }

        [TestMethod]
        [Timeout(Timeout)]
        public void ConePlaneIntersection_WithoutUDomain()
        {
            ConicalSurface cone = new ConicalSurface(GeoPoint.Origin, GeoVector.XAxis, GeoVector.YAxis, GeoVector.ZAxis, Math.PI / 6);
            // a plane parallel to the axis: a hyperbola, the case that lists the u values inside the bounds
            PlaneSurface plane = new PlaneSurface(new Plane(new GeoPoint(0.5, 0, 0), GeoVector.YAxis, GeoVector.ZAxis));
            IDualSurfaceCurve[] bounded = cone.GetPlaneIntersection(plane, 0.0, TwoPi, 0.1, 5.0, Precision.eps);
            IDualSurfaceCurve[] whole = cone.GetPlaneIntersection(plane, -double.MaxValue, double.MaxValue, 0.1, 5.0, Precision.eps);
            Assert.IsNotNull(whole);
            Assert.IsTrue(bounded.Length > 0);
        }

        [TestMethod]
        [Timeout(Timeout)]
        public void CylinderPlaneIntersection_WithoutUDomain()
        {
            CylindricalSurface cylinder = new CylindricalSurface(GeoPoint.Origin, 2 * GeoVector.XAxis, 2 * GeoVector.YAxis, GeoVector.ZAxis);
            PlaneSurface plane = new PlaneSurface(new Plane(GeoPoint.Origin, GeoVector.XAxis, new GeoVector(0, 1, 1)));
            IDualSurfaceCurve[] whole = cylinder.GetPlaneIntersection(plane, -double.MaxValue, double.MaxValue, -10.0, 10.0, Precision.eps);
            Assert.IsNotNull(whole);
            foreach (IDualSurfaceCurve curve in whole)
            {   // the 2d curve must be usable
                Assert.IsTrue(curve.Curve2D1.Length < 1e6);
            }
        }

        // ---- 2d ----

        [TestMethod]
        [Timeout(Timeout)]
        public void SineCurve2D_FarStartParameter()
        {
            // an ordinary curve for comparison: one inflection point per half period
            Assert.AreEqual(4, new SineCurve2D(0.5, 4 * Math.PI, ModOp2D.Identity).GetInflectionPoints().Length);
            foreach (double start in new[] { 1e12 + 0.5, -1e12, 1e300, double.MaxValue, double.PositiveInfinity })
            {
                SineCurve2D sine = new SineCurve2D(start, 4 * Math.PI, ModOp2D.Identity);
                double[] inflections = sine.GetInflectionPoints();
                Assert.IsTrue(inflections.Length <= 5, start.ToString());
                if (Math.Abs(start) < 1e13) Assert.IsTrue(inflections.Length >= 3, start.ToString());
            }
        }

        [TestMethod]
        [Timeout(Timeout)]
        [DataRow(double.MaxValue)]
        [DataRow(double.PositiveInfinity)]
        [DataRow(double.NegativeInfinity)]
        public void SineCurve2D_RangeWithoutEndThrows(double udiff)
        {
            SineCurve2D sine = new SineCurve2D(0.0, udiff, ModOp2D.Identity);
            Assert.ThrowsException<InvalidOperationException>(() => sine.GetInflectionPoints());
        }

        [TestMethod]
        [Timeout(Timeout)]
        public void BoundingRect_ContainsPeriodic()
        {
            BoundingRect rect = new BoundingRect(1.0, 0.0, 3.0, 1.0);
            Assert.IsTrue(rect.ContainsPeriodic(new GeoPoint2D(2.0 - 3 * TwoPi, 0.5), TwoPi, 0.0));
            Assert.IsFalse(rect.ContainsPeriodic(new GeoPoint2D(4.0 + 3 * TwoPi, 0.5), TwoPi, 0.0));
            Assert.IsTrue(rect.ContainsPeriodic(new GeoPoint2D(2.0 + 1e12 * 4.0, 0.5), 4.0, 0.0), "far away, an exact multiple of the period");
            rect.ContainsPeriodic(new GeoPoint2D(double.MaxValue, 0.5), TwoPi, 0.0); // some angle, but it returns
            Assert.IsFalse(rect.ContainsPeriodic(new GeoPoint2D(double.PositiveInfinity, 0.5), TwoPi, 0.0));
            // a rectangle open to the right contains a representative of every u
            BoundingRect open = new BoundingRect(1.0, 0.0, double.MaxValue, 1.0);
            Assert.IsTrue(open.ContainsPeriodic(new GeoPoint2D(0.5, 0.5), TwoPi, 0.0));
            Assert.IsFalse(open.ContainsPeriodic(new GeoPoint2D(0.5, 1.5), TwoPi, 0.0));
            open = new BoundingRect(-double.MaxValue, 0.0, 1.0, 1.0);
            Assert.IsTrue(open.ContainsPeriodic(new GeoPoint2D(5.0, 0.5), TwoPi, 0.0));
        }
    }
}
