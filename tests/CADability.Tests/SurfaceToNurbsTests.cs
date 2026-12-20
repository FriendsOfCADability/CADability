using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// Tests for <see cref="SurfaceExtension.ToNurbs"/>: it did not return for a surface without a
    /// <see cref="ISurface.Domain"/> (an endless loop in <see cref="Ellipse.StartParameter"/> with the limits of the empty
    /// domain), and it placed points at the distance of the precision, so that a domain of a full period got far too few
    /// points (deviations of the size of the surface) and any other domain far too many.
    /// </summary>
    [TestClass]
    public class SurfaceToNurbsTests
    {
        private const int generous = 60000; // ms; the conversions take less than a second

        private static ISurface Make(string kind)
        {
            switch (kind)
            {
                case "torus": return new ToroidalSurface(GeoPoint.Origin, GeoVector.XAxis, GeoVector.YAxis, GeoVector.ZAxis, 10, 3);
                case "cylinder": return new CylindricalSurface(GeoPoint.Origin, 5 * GeoVector.XAxis, 5 * GeoVector.YAxis, GeoVector.ZAxis);
                case "cone": return new ConicalSurface(GeoPoint.Origin, GeoVector.XAxis, GeoVector.YAxis, GeoVector.ZAxis, Math.PI / 6);
                case "revolution": return new SurfaceOfRevolution(Line.TwoPoints(new GeoPoint(5, 0, 0), new GeoPoint(8, 0, 10)), GeoPoint.Origin, GeoVector.ZAxis);
                case "sphere": return new SphericalSurface(GeoPoint.Origin, 5 * GeoVector.XAxis, 5 * GeoVector.YAxis, 5 * GeoVector.ZAxis);
                default: throw new ArgumentException(kind);
            }
        }

        /// <summary>The domain with all periods of the surface in full; 1..11 where it has no period and no bounds.</summary>
        private static BoundingRect FullPeriods(ISurface surface)
        {
            surface.GetNaturalBounds(out double umin, out double umax, out double vmin, out double vmax);
            if (surface.IsUPeriodic) { umin = 0.0; umax = surface.UPeriod; }
            else if (Math.Abs(umin) > 1e10 || Math.Abs(umax) > 1e10) { umin = 1.0; umax = 11.0; }
            if (surface.IsVPeriodic) { vmin = 0.0; vmax = surface.VPeriod; }
            else if (Math.Abs(vmin) > 1e10 || Math.Abs(vmax) > 1e10) { vmin = 1.0; vmax = 11.0; }
            return new BoundingRect(umin, vmin, umax, vmax);
        }

        /// <summary>
        /// The largest distance of both surfaces at the same uv positions in <paramref name="domain"/>, at positions which
        /// are not the grid of the approximation.
        /// </summary>
        private static double Deviation(ISurface surface, NurbsSurface nurbs, BoundingRect domain)
        {
            const int n = 61;
            double res = 0.0;
            for (int i = 0; i < n; i++)
            {
                double u = domain.Left + domain.Width * (i + 0.37) / n;
                for (int j = 0; j < n; j++)
                {
                    GeoPoint2D uv = new GeoPoint2D(u, domain.Bottom + domain.Height * (j + 0.59) / n);
                    res = Math.Max(res, surface.PointAt(uv) | nurbs.PointAt(uv));
                }
            }
            return res;
        }

        [TestMethod]
        [Timeout(generous)]
        [DataRow(1e-2)]
        [DataRow(1e-4)]
        [DataRow(1e-6)]
        public void TorusWithoutDomainReturnsWithinPrecision(double precision)
        {
            ISurface torus = Make("torus");
            Assert.IsFalse(torus.HasDomain);

            NurbsSurface nurbs = torus.ToNurbs(precision);

            Assert.IsNotNull(nurbs);
            double deviation = Deviation(torus, nurbs, new BoundingRect(0, 0, 2 * Math.PI, 2 * Math.PI));
            Assert.IsTrue(deviation <= precision, $"deviation {deviation:g3} at precision {precision:g3}");
            Assert.IsTrue(nurbs.Poles.Length < 20000, $"{nurbs.Poles.GetLength(0)} x {nurbs.Poles.GetLength(1)} poles");
        }

        [TestMethod]
        [Timeout(generous)]
        [DataRow("torus", 1e-1)]
        [DataRow("torus", 1e-2)]
        [DataRow("torus", 1e-4)]
        [DataRow("cylinder", 1e-1)]
        [DataRow("cylinder", 1e-2)]
        [DataRow("cylinder", 1e-4)]
        [DataRow("cone", 1e-1)]
        [DataRow("cone", 1e-2)]
        [DataRow("cone", 1e-4)]
        [DataRow("revolution", 1e-1)]
        [DataRow("revolution", 1e-2)]
        [DataRow("revolution", 1e-4)]
        public void FullPeriodIsWithinPrecision(string kind, double precision)
        {
            ISurface surface = Make(kind);
            BoundingRect domain = FullPeriods(surface);
            surface.Domain = domain;

            NurbsSurface nurbs = surface.ToNurbs(precision);

            Assert.IsNotNull(nurbs);
            double deviation = Deviation(surface, nurbs, domain);
            Assert.IsTrue(deviation <= precision, $"deviation {deviation:g3} at precision {precision:g3}");
            Assert.IsTrue(nurbs.Poles.Length < 20000, $"{nurbs.Poles.GetLength(0)} x {nurbs.Poles.GetLength(1)} poles");
        }

        [TestMethod]
        [Timeout(generous)]
        public void PatchDoesNotNeedAPolePerPrecisionStep()
        {   // 1.3 x 1 in uv on a torus of radii 10 and 3: the points used to be 1e-3 apart, 17000 x 3000 of them
            ISurface torus = Make("torus");
            BoundingRect domain = new BoundingRect(0.2, 1, 1.5, 2);
            torus.Domain = domain;

            NurbsSurface nurbs = torus.ToNurbs(1e-3);

            Assert.IsNotNull(nurbs);
            Assert.IsTrue(nurbs.Poles.Length < 1000, $"{nurbs.Poles.GetLength(0)} x {nurbs.Poles.GetLength(1)} poles");
            double deviation = Deviation(torus, nurbs, domain);
            Assert.IsTrue(deviation <= 1e-3, $"deviation {deviation:g3}");
        }

        [TestMethod]
        [Timeout(generous)]
        public void ResultCoversTheDomainExtendedByOnePercent()
        {
            ISurface torus = Make("torus");
            torus.Domain = new BoundingRect(0.2, 1, 1.5, 2);

            NurbsSurface nurbs = torus.ToNurbs(1e-3);

            nurbs.GetNaturalBounds(out double umin, out double umax, out double vmin, out double vmax);
            double d = 2 * Math.PI / 100; // of the period, both directions of a torus are periodic
            Assert.AreEqual(0.2 - d, umin, 1e-12);
            Assert.AreEqual(1.5 + d, umax, 1e-12);
            Assert.AreEqual(1 - d, vmin, 1e-12);
            Assert.AreEqual(2 + d, vmax, 1e-12);
        }

        [TestMethod]
        [Timeout(generous)]
        public void SphereWithPolesAndSurfaceWithoutBoundsReturnNull()
        {
            Assert.IsNull(Make("sphere").ToNurbs(1e-3), "sphere without domain: the poles are in its natural bounds");
            Assert.IsNull(new PlaneSurface(Plane.XYPlane).ToNurbs(1e-3), "plane without domain");
            Assert.IsNull(Make("cylinder").ToNurbs(1e-3), "cylinder without domain: no bounds along the axis");
        }

        [TestMethod]
        [Timeout(generous)]
        public void NurbsSurfaceIsReturnedAsItIs()
        {
            ISurface torus = Make("torus");
            NurbsSurface nurbs = torus.ToNurbs(1e-2);
            Assert.AreSame(nurbs, nurbs.ToNurbs(1e-6));
        }

        [TestMethod]
        [Timeout(generous)]
        [DataRow(double.MaxValue)]
        [DataRow(-double.MaxValue)]
        [DataRow(1e30)]
        [DataRow(-1e12)]
        public void EllipseStartParameterFarAwayReturns(double parameter)
        {   // subtracting 2*pi does not change such values, the setter never returned
            Ellipse circle = Ellipse.Construct();
            circle.SetCirclePlaneCenterRadius(Plane.XYPlane, GeoPoint.Origin, 2.0);

            circle.StartParameter = parameter;

            Assert.IsTrue(Math.Abs(circle.StartParameter) <= 2 * Math.PI, $"start parameter {circle.StartParameter}");
            double difference = Math.IEEERemainder(circle.StartParameter - parameter % (2 * Math.PI), 2 * Math.PI);
            Assert.AreEqual(0.0, difference, 1e-12);
        }

        [TestMethod]
        [DataRow(7.0)]
        [DataRow(-7.0)]
        [DataRow(100.0)]
        [DataRow(2 * Math.PI)]
        [DataRow(1.0)]
        public void EllipseStartParameterNearbyIsUnchanged(double parameter)
        {   // exactly the values the setter stored before: reduced by full turns one by one, 2*pi stays 2*pi
            double expected = parameter;
            while (expected > 2.0 * Math.PI) expected -= 2.0 * Math.PI;
            while (expected < -2.0 * Math.PI) expected += 2.0 * Math.PI;
            Ellipse circle = Ellipse.Construct();
            circle.SetCirclePlaneCenterRadius(Plane.XYPlane, GeoPoint.Origin, 2.0);

            circle.StartParameter = parameter;

            Assert.AreEqual(expected, circle.StartParameter);
        }

        [TestMethod]
        [Timeout(generous)]
        public void EllipseStartParameterInfiniteThrows()
        {
            Ellipse circle = Ellipse.Construct();
            circle.SetCirclePlaneCenterRadius(Plane.XYPlane, GeoPoint.Origin, 2.0);
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => circle.StartParameter = double.PositiveInfinity);
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => circle.StartParameter = double.NegativeInfinity);
        }
    }
}
