using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// <see cref="ISurface.DerivativeAt"/> and <see cref="ISurface.Derivative2At"/> replace the former names DerivationAt and
    /// Derivation2At, which stay as obsolete members that forward to them.
    /// </summary>
    [TestClass]
    public class DerivationAtCompatibilityTests
    {
        [TestMethod]
        public void the_former_names_give_the_same_derivatives()
        {
            ISurface surface = new CylindricalSurface(new GeoPoint(1, 2, 3), 4 * GeoVector.XAxis, 4 * GeoVector.YAxis, GeoVector.ZAxis);
            GeoPoint2D uv = new GeoPoint2D(0.7, 1.3);
            surface.DerivativeAt(uv, out GeoPoint p, out GeoVector du, out GeoVector dv);
            surface.Derivative2At(uv, out GeoPoint p2, out GeoVector du2, out GeoVector dv2, out GeoVector duu, out GeoVector dvv, out GeoVector duv);
#pragma warning disable CS0618 // the obsolete names are what this test is about
            surface.DerivationAt(uv, out GeoPoint q, out GeoVector qu, out GeoVector qv);
            surface.Derivation2At(uv, out GeoPoint q2, out GeoVector qu2, out GeoVector qv2, out GeoVector quu, out GeoVector qvv, out GeoVector quv);
#pragma warning restore CS0618
            Assert.AreEqual(p, q);
            Assert.AreEqual(du, qu);
            Assert.AreEqual(dv, qv);
            Assert.AreEqual(p2, q2);
            Assert.AreEqual(duu, quu);
            Assert.AreEqual(dvv, qvv);
            Assert.AreEqual(duv, quv);
            Assert.AreEqual(surface.PointAt(uv), p);
        }
    }
}
