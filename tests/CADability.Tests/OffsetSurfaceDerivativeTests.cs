using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// <see cref="OffsetSurface.Derivative2At"/> returns the point and the derivatives of the offset surface (issue #679).
    /// It used to return those of the base surface, while <see cref="OffsetSurface.PointAt"/>, <see cref="OffsetSurface.UDirection"/>
    /// and <see cref="OffsetSurface.VDirection"/> were those of the offset surface. The foot point iteration on the intersection
    /// of two offset surfaces, which finds the ends of the spine of a fillet, evaluates its residual with Derivative2At: at the
    /// crest of a screw thread, where the two base surfaces meet, it saw a residual of 0 and stopped, 1.9 off the intersection.
    /// </summary>
    [TestClass]
    public class OffsetSurfaceDerivativeTests
    {
        /// <summary>A flank of a thread around the z-axis: a helical sweep of a line inclined against the axis.</summary>
        private static HelicalSweepSurface Flank()
        {
            Line profile = Line.TwoPoints(new GeoPoint(30, 0, 0), new GeoPoint(36, 0, 2));
            return new HelicalSweepSurface(profile, 5.0, new Axis(GeoPoint.Origin, GeoVector.ZAxis));
        }

        private static void AssertDerivativesOfOffsetSurface(ISurface baseSurface, double offset, BoundingRect domain)
        {
            OffsetSurface surface = new OffsetSurface(baseSurface, offset);
            surface.Domain = domain;
            double h = 1e-5;
            for (int i = 0; i <= 4; i++)
            {
                for (int j = 0; j <= 4; j++)
                {
                    GeoPoint2D uv = new GeoPoint2D(domain.Left + (i + 0.5) * domain.Width / 5, domain.Bottom + (j + 0.5) * domain.Height / 5);
                    surface.Derivative2At(uv, out GeoPoint location, out GeoVector du, out GeoVector dv, out GeoVector duu, out GeoVector dvv, out GeoVector duv);
                    Assert.AreEqual(0.0, location | surface.PointAt(uv), 1e-10, $"location at {uv}");
                    Assert.AreEqual(Math.Abs(offset), baseSurface.GetDistance(location), 1e-8, $"distance to the base surface at {uv}");
                    Assert.AreEqual(0.0, (du - surface.UDirection(uv)).Length, 1e-8, $"du at {uv}");
                    Assert.AreEqual(0.0, (dv - surface.VDirection(uv)).Length, 1e-8, $"dv at {uv}");
                    // the first derivatives are those of PointAt
                    GeoVector duNumeric = (1.0 / (2 * h)) * (surface.PointAt(new GeoPoint2D(uv.x + h, uv.y)) - surface.PointAt(new GeoPoint2D(uv.x - h, uv.y)));
                    GeoVector dvNumeric = (1.0 / (2 * h)) * (surface.PointAt(new GeoPoint2D(uv.x, uv.y + h)) - surface.PointAt(new GeoPoint2D(uv.x, uv.y - h)));
                    Assert.AreEqual(0.0, (du - duNumeric).Length, 1e-5 * Math.Max(1.0, du.Length), $"du against differences at {uv}");
                    Assert.AreEqual(0.0, (dv - dvNumeric).Length, 1e-5 * Math.Max(1.0, dv.Length), $"dv against differences at {uv}");
                    // the second derivatives are those of the first derivatives
                    GeoVector duuNumeric = (1.0 / (2 * h)) * (surface.UDirection(new GeoPoint2D(uv.x + h, uv.y)) - surface.UDirection(new GeoPoint2D(uv.x - h, uv.y)));
                    GeoVector dvvNumeric = (1.0 / (2 * h)) * (surface.VDirection(new GeoPoint2D(uv.x, uv.y + h)) - surface.VDirection(new GeoPoint2D(uv.x, uv.y - h)));
                    GeoVector duvNumeric = (1.0 / (2 * h)) * (surface.UDirection(new GeoPoint2D(uv.x, uv.y + h)) - surface.UDirection(new GeoPoint2D(uv.x, uv.y - h)));
                    Assert.AreEqual(0.0, (duu - duuNumeric).Length, 1e-3 * Math.Max(1.0, duuNumeric.Length), $"duu at {uv}");
                    Assert.AreEqual(0.0, (dvv - dvvNumeric).Length, 1e-3 * Math.Max(1.0, dvvNumeric.Length), $"dvv at {uv}");
                    Assert.AreEqual(0.0, (duv - duvNumeric).Length, 1e-3 * Math.Max(1.0, duvNumeric.Length), $"duv at {uv}");
                }
            }
        }

        [TestMethod]
        public void the_derivatives_of_an_offset_helical_sweep_are_those_of_the_offset_surface()
        {
            AssertDerivativesOfOffsetSurface(Flank(), -1.0, new BoundingRect(0.0, 0.0, 1.0, 2 * Math.PI));
            AssertDerivativesOfOffsetSurface(Flank(), 1.0, new BoundingRect(0.0, 0.0, 1.0, 2 * Math.PI));
        }

        [TestMethod]
        public void the_derivatives_of_an_offset_sphere_are_those_of_the_offset_surface()
        {
            SphericalSurface sphere = new SphericalSurface(new GeoPoint(1, 2, 3), 5 * GeoVector.XAxis, 5 * GeoVector.YAxis, 5 * GeoVector.ZAxis);
            AssertDerivativesOfOffsetSurface(sphere, 2.0, new BoundingRect(0.0, -1.0, Math.PI, 1.0));
        }
    }
}
