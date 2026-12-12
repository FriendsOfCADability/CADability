using System;
using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// A <see cref="BSpline"/> caches a lot of data derived from its poles, weights and knots: the NURBS helpers, the
    /// explicit polynomial form, the length, the extent, the tetraeder hull. Every change of the curve must discard
    /// all of it. The reference here is always a fresh BSpline built from the changed data, which has no cache yet.
    /// </summary>
    [TestClass]
    public class BSplineCacheTests
    {
        private static BSpline MakeSpline()
        {
            BSpline bsp = BSpline.Construct();
            GeoPoint[] pts = { new GeoPoint(0, 0, 0), new GeoPoint(10, 5, 1), new GeoPoint(20, -3, 0), new GeoPoint(30, 4, -1), new GeoPoint(40, 0, 0) };
            bsp.SetData(3, pts, null, new double[] { 0, 0.5, 1 }, new int[] { 4, 1, 4 }, false);
            return bsp;
        }

        private static BSpline FreshCopy(BSpline bsp)
        {
            BSpline res = BSpline.Construct();
            res.SetData(bsp.Degree, bsp.Poles, bsp.Weights, bsp.Knots, bsp.Multiplicities, false);
            return res;
        }

        private static void AssertSamePoints(BSpline bsp, ExplicitPCurve3D explicitCurve)
        {
            double[] knots = bsp.Knots;
            for (int i = 0; i <= 10; i++)
            {
                double u = knots[0] + i * (knots[knots.Length - 1] - knots[0]) / 10;
                GeoPoint expected = bsp.PointAtParam(u);
                Assert.IsTrue((expected | explicitCurve.PointAt(u)) < 1e-9, $"the explicit curve is off at u={u}");
            }
        }

        [TestMethod]
        public void explicit_curve_of_a_fresh_spline_is_available()
        {
            // the NURBS helper is built lazily: asking for the explicit curve first must build it
            BSpline bsp = MakeSpline();
            ExplicitPCurve3D explicitCurve = ((IExplicitPCurve3D)bsp).GetExplicitPCurve3D();
            Assert.IsNotNull(explicitCurve);
            AssertSamePoints(bsp, explicitCurve);
        }

        [TestMethod]
        public void explicit_curve_follows_modify()
        {
            BSpline bsp = MakeSpline();
            ExplicitPCurve3D before = ((IExplicitPCurve3D)bsp).GetExplicitPCurve3D();
            bsp.Modify(ModOp.Translate(5, 0, 0));
            AssertSamePoints(bsp, ((IExplicitPCurve3D)bsp).GetExplicitPCurve3D());
            GC.KeepAlive(before); // the cache is a weak reference, it must not just be collected
        }

        [TestMethod]
        public void explicit_curve_follows_reverse()
        {
            BSpline bsp = MakeSpline();
            ExplicitPCurve3D before = ((IExplicitPCurve3D)bsp).GetExplicitPCurve3D();
            ((ICurve)bsp).Reverse();
            AssertSamePoints(bsp, ((IExplicitPCurve3D)bsp).GetExplicitPCurve3D());
            GC.KeepAlive(before);
        }

        [TestMethod]
        public void trim_discards_length_extent_and_explicit_curve()
        {
            BSpline bsp = MakeSpline();
            ICurve curve = bsp;
            // fill the caches
            double lengthBefore = curve.Length;
            BoundingCube extentBefore = curve.GetExtent();
            ExplicitPCurve3D before = ((IExplicitPCurve3D)bsp).GetExplicitPCurve3D();
            Assert.IsTrue(lengthBefore > 0 && !extentBefore.IsEmpty);

            curve.Trim(0.2, 0.7);
            curve.Reverse();
            ICurve fresh = FreshCopy(bsp);
            Assert.AreEqual(fresh.Length, curve.Length, 1e-9, "the trimmed curve kept its old length");
            BoundingCube extent = curve.GetExtent(), freshExtent = fresh.GetExtent();
            double[] got = { extent.Xmin, extent.Xmax, extent.Ymin, extent.Ymax, extent.Zmin, extent.Zmax };
            double[] expected = { freshExtent.Xmin, freshExtent.Xmax, freshExtent.Ymin, freshExtent.Ymax, freshExtent.Zmin, freshExtent.Zmax };
            for (int i = 0; i < 6; i++) Assert.AreEqual(expected[i], got[i], 1e-6, "the trimmed curve kept its old extent");
            AssertSamePoints(bsp, ((IExplicitPCurve3D)bsp).GetExplicitPCurve3D());
            GC.KeepAlive(before);
        }
    }
}
