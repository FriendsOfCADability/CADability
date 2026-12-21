using CADability.GeoObject;
using System;

namespace CADability.Tests
{
    [TestClass]
    public class HelicalSweepSurfaceTests
    {
        /// <summary>
        /// A helical sweep around the z-axis with a profile which is a line from (10,0,zOffset) to (20,0,zOffset).
        /// With zOffset != 0 the profile does not lie in the plane of the axis location.
        /// </summary>
        private static HelicalSweepSurface MakeSurface(double zOffset, double pitch)
        {
            Line profile = Line.TwoPoints(new GeoPoint(10, 0, zOffset), new GeoPoint(20, 0, zOffset));
            return new HelicalSweepSurface(profile, pitch, new Axis(GeoPoint.Origin, GeoVector.ZAxis));
        }

        private static void AssertFixedUMatchesSurface(HelicalSweepSurface surface, double u, double vmin, double vmax)
        {
            ICurve fu = surface.FixedU(u, vmin, vmax);
            for (int i = 0; i <= 10; ++i)
            {
                double t = i / 10.0;
                double v = vmin + t * (vmax - vmin);
                GeoPoint onSurface = surface.PointAt(new GeoPoint2D(u, v));
                GeoPoint onCurve = fu.PointAt(t);
                Assert.IsTrue((onSurface | onCurve) < 1e-8,
                    $"u={u} v={v}: surface {onSurface} != curve {onCurve} (distance {(onSurface | onCurve)})");
            }
        }

        [TestMethod]
        public void FixedU_ProfileInAxisPlane()
        {
            HelicalSweepSurface s = MakeSurface(0.0, 5.0);
            AssertFixedUMatchesSurface(s, 0.0, 0.0, 4 * Math.PI);
            AssertFixedUMatchesSurface(s, 0.5, 0.0, 4 * Math.PI);
        }

        [TestMethod]
        public void FixedU_ProfileOffsetAlongTheAxis()
        {   // the profile is 2.5 (half a pitch) above the axis location
            HelicalSweepSurface s = MakeSurface(2.5, 5.0);
            AssertFixedUMatchesSurface(s, 0.0, 0.0, 4 * Math.PI);
            AssertFixedUMatchesSurface(s, 0.5, 0.0, 4 * Math.PI);
        }

        [TestMethod]
        public void FixedU_StartingAtANonZeroV()
        {
            HelicalSweepSurface s = MakeSurface(2.5, 5.0);
            AssertFixedUMatchesSurface(s, 0.3, 1.0, 1.0 + 4 * Math.PI);
            AssertFixedUMatchesSurface(s, 0.3, -2.0, 3.0);
        }

        [TestMethod]
        public void FixedU_NegativePitch()
        {
            HelicalSweepSurface s = MakeSurface(1.0, -5.0);
            AssertFixedUMatchesSurface(s, 0.7, 0.5, 0.5 + 3 * Math.PI);
        }

        [TestMethod]
        public void FixedU_TiltedAxis()
        {
            Line profile = Line.TwoPoints(new GeoPoint(10, 0, 3), new GeoPoint(20, 0, 3));
            HelicalSweepSurface s = new HelicalSweepSurface(profile, 5.0, new Axis(new GeoPoint(1, 2, 3), new GeoVector(1, 1, 1)));
            AssertFixedUMatchesSurface(s, 0.4, 0.7, 0.7 + 4 * Math.PI);
        }

        /// <summary>
        /// The lower and the upper flank of the thread in RoundEdgesBug2.cdb.json.
        /// </summary>
        private static HelicalSweepSurface[] ThreadFlanks(double pitch)
        {
            Axis axis = new Axis(GeoPoint.Origin, GeoVector.YAxis);
            GeoPoint tip = new GeoPoint(36.22830985915496, 4.9455105633802745, 0);
            return
            [
                new HelicalSweepSurface(Line.TwoPoints(new GeoPoint(28.237623239436648, 2.11010563380281, 0), tip), pitch, axis),
                new HelicalSweepSurface(Line.TwoPoints(tip, new GeoPoint(27.464330985915513, 8.038679577464784, 0)), pitch, axis)
            ];
        }

        /// <summary>
        /// The foot point of a point beside the surface, as it is needed for the spine of a fillet. It used to be found on
        /// the extension of the profile on the opposite side of the axis (u==8.7), RoundEdges then did not terminate in
        /// reasonable time.
        /// </summary>
        [TestMethod]
        [DataRow(10.0)]
        [DataRow(-10.0)]
        public void PositionOf_PointBesideTheSurface(double pitch)
        {
            foreach (HelicalSweepSurface s in ThreadFlanks(pitch))
            {
                foreach (double distance in new[] { -1.0, -0.1, 0.0, 0.1, 1.0 })
                {
                    for (int i = 1; i < 10; i++)
                    {
                        for (int j = -8; j <= 40; j++)
                        {
                            GeoPoint2D uv = new GeoPoint2D(i / 10.0, j * 0.7);
                            GeoPoint p = s.PointAt(uv) + distance * s.GetNormal(uv).Normalized;
                            GeoPoint2D found = s.PositionOf(p);
                            Assert.IsTrue((found | uv) < 1e-6, $"pitch {pitch}, distance {distance}: {uv} expected, {found} found");
                        }
                    }
                }
            }
        }

        [TestMethod]
        public void PositionOf_PointOnTheExtendedSurface()
        {
            foreach (HelicalSweepSurface s in ThreadFlanks(10.0))
            {
                foreach (double u in new[] { -0.05, 1.05 })
                {
                    GeoPoint2D uv = new GeoPoint2D(u, 17.0);
                    GeoPoint2D found = s.PositionOf(s.PointAt(uv));
                    Assert.IsTrue((found | uv) < 1e-6, $"{uv} expected, {found} found");
                }
            }
        }

        [TestMethod]
        public void SameGeometry_RespectsTheOrientation()
        {
            BoundingRect domain = new BoundingRect(0, 0, 1, Math.PI);
            foreach (HelicalSweepSurface s in ThreadFlanks(10.0))
            {
                ISurface same = s.Clone();
                Assert.IsTrue(s.SameGeometry(domain, same, domain, Precision.eps, out ModOp2D toSame));
                Assert.IsTrue(toSame.Determinant > 0);
                ISurface reversed = s.Clone();
                reversed.ReverseOrientation();
                Assert.IsTrue(s.SameGeometry(domain, reversed, domain, Precision.eps, out ModOp2D toReversed));
                Assert.IsTrue(toReversed.Determinant < 0, "the surfaces are oppositely oriented");
                GeoPoint2D uv = new GeoPoint2D(0.3, 1.2);
                Assert.IsTrue((s.PointAt(uv) | reversed.PointAt(toReversed * uv)) < 1e-9);
            }
        }

        /// <summary>
        /// Rigid motions, reflections, scalings and combinations of them. All of them map a screw motion onto a screw motion.
        /// </summary>
        internal static (string name, ModOp m)[] Modifications()
        {
            Plane throughAxis = new Plane(GeoPoint.Origin, GeoVector.YAxis, GeoVector.ZAxis);
            Plane perpendicular = new Plane(new GeoPoint(0, 0, 3), GeoVector.XAxis, GeoVector.YAxis);
            Plane oblique = new Plane(new GeoPoint(5, 6, 7), new GeoVector(1, 2, 3), new GeoVector(-2, 1, 1));
            ModOp rotate = ModOp.Rotate(new GeoPoint(1, 2, 3), new GeoVector(1, 1, 0), new SweepAngle(0.7));
            return
            [
                ("rotate", rotate),
                ("reflect, plane through the axis", ModOp.ReflectPlane(throughAxis)),
                ("reflect, plane perpendicular to the axis", ModOp.ReflectPlane(perpendicular)),
                ("reflect, oblique plane", ModOp.ReflectPlane(oblique)),
                ("reflect twice", ModOp.ReflectPlane(oblique) * ModOp.ReflectPlane(throughAxis)),
                ("reflect at a point", ModOp.Scale(new GeoPoint(1, 2, 3), -1.0)),
                ("scale 2", ModOp.Scale(new GeoPoint(1, 2, 3), 2.0)),
                ("scale 0.1", ModOp.Scale(GeoPoint.Origin, 0.1)),
                ("scale, rotate and reflect", ModOp.Scale(new GeoPoint(1, 2, 3), 2.5) * rotate * ModOp.ReflectPlane(oblique)),
            ];
        }

        /// <summary>
        /// The modified surface must be the modified point set with the same parametrization, because the 2d curves of the
        /// faces are not changed by a modification. The pitch used to be copied unchanged: scaled surfaces had the wrong
        /// pitch and reflected ones the wrong handedness.
        /// </summary>
        [TestMethod]
        [DataRow(5.0)]
        [DataRow(-5.0)]
        public void GetModified_KeepsTheParametrization(double pitch)
        {
            foreach ((string name, ModOp m) in Modifications())
            {
                HelicalSweepSurface s = MakeSurface(2.5, pitch);
                HelicalSweepSurface modified = (HelicalSweepSurface)s.GetModified(m);
                HelicalSweepSurface back = (HelicalSweepSurface)modified.GetModified(m.GetInverse());
                for (int i = 0; i <= 4; i++)
                {
                    for (int j = -5; j <= 20; j++)
                    {
                        GeoPoint2D uv = new GeoPoint2D(i / 4.0, j * 0.7);
                        string at = $"{name}, pitch {pitch}, {uv}";
                        GeoPoint expected = m * s.PointAt(uv);
                        Assert.IsTrue((expected | modified.PointAt(uv)) < 1e-8, at + ": PointAt");
                        Assert.IsTrue((m * s.UDirection(uv) - modified.UDirection(uv)).Length < 1e-8, at + ": UDirection");
                        Assert.IsTrue((m * s.VDirection(uv) - modified.VDirection(uv)).Length < 1e-8, at + ": VDirection");
                        Assert.IsTrue((modified.PositionOf(expected) | uv) < 1e-6, at + ": PositionOf");
                        Assert.IsTrue((s.PointAt(uv) | back.PointAt(uv)) < 1e-8, at + ": inverse");
                    }
                }
                AssertFixedUMatchesSurface(modified, 0.3, 1.0, 1.0 + 4 * Math.PI);
            }
        }

        [TestMethod]
        public void GetModified_ScaledAlongTheAxisOnly()
        {   // not a similarity transformation, but the result is still a screw motion
            HelicalSweepSurface s = MakeSurface(2.5, 5.0);
            foreach (double factor in new[] { 2.0, -0.5 })
            {
                ModOp m = ModOp.Scale(1.0, 1.0, factor);
                ISurface modified = s.GetModified(m);
                GeoPoint2D uv = new GeoPoint2D(0.3, 8.0);
                Assert.IsTrue((m * s.PointAt(uv) | modified.PointAt(uv)) < 1e-8, "factor " + factor);
            }
        }
    }
}
