using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// <see cref="ConicalSurface.GetOffsetSurface(double, out ModOp2D)"/> moves the cone by the offset along its normal. A cone
    /// in a left-handed system (as STEP files often have them) has its normal pointing towards the axis; the offset ignored
    /// that and moved such a cone outward instead of inward (ShapeIt 71260e0, the inner offset of OffsetBug4).
    /// </summary>
    [TestClass]
    public class ConicalOffsetSurfaceTests
    {
        private static ConicalSurface Cone(bool rightHanded)
        {
            GeoVector diry = rightHanded ? GeoVector.YAxis : -GeoVector.YAxis;
            return new ConicalSurface(GeoPoint.Origin, GeoVector.XAxis, diry, GeoVector.ZAxis, Math.PI / 6);
        }

        [TestMethod]
        [DataRow(true, 1.0)]
        [DataRow(true, -1.0)]
        [DataRow(false, 1.0)]
        [DataRow(false, -1.0)]
        public void the_offset_surface_contains_the_point_moved_along_the_normal(bool rightHanded, double offset)
        {
            ConicalSurface cone = Cone(rightHanded);
            GeoPoint2D uv = new GeoPoint2D(0.7, 10);
            GeoPoint moved = cone.PointAt(uv) + offset * cone.GetNormal(uv).Normalized;

            ISurface offsetSurface = cone.GetOffsetSurface(offset, out ModOp2D mod);

            GeoPoint onOffset = offsetSurface.PointAt(offsetSurface.PositionOf(moved));
            Assert.AreEqual(0.0, onOffset | moved, 1e-9, "the moved point lies on the offset surface");
            Assert.AreEqual(0.0, offsetSurface.PointAt(mod * uv) | moved, 1e-9, "mod maps (u, v) to the moved point");
        }
    }
}
