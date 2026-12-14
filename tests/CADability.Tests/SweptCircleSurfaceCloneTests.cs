using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// <see cref="SweptCircleSurface.Clone"/> must give the same surface with the same (u,v) system. It used to
    /// recalculate the normal of the plane of the spine, which defines the frame of the circles and with it v. After a
    /// reflection that normal may point the other way, and the 2d outline of a cloned face then described another part
    /// of the pipe.
    /// </summary>
    [TestClass]
    public class SweptCircleSurfaceCloneTests
    {
        private static void AssertSameParametrization(ISurface original, ISurface clone, BoundingRect domain)
        {
            for (int i = 0; i <= 4; i++)
            {
                for (int j = 0; j <= 4; j++)
                {
                    GeoPoint2D uv = new GeoPoint2D(domain.Left + i * domain.Width / 4, domain.Bottom + j * domain.Height / 4);
                    double distance = original.PointAt(uv) | clone.PointAt(uv);
                    Assert.IsTrue(distance < 1e-6, $"the clone is {distance} away at {uv}");
                }
            }
        }

        [TestMethod]
        [DataRow(0.0, 0.0, 1.0)]
        [DataRow(1.0, 0.0, 0.0)]
        [DataRow(0.0, 1.0, 0.0)]
        public void TheCloneOfAMirroredPipeHasTheSameParametrization(double nx, double ny, double nz)
        {
            Ellipse spine = Ellipse.Construct();
            spine.SetArcPlaneCenterRadiusAngles(Plane.XYPlane, new GeoPoint(1, 2, 3), 10, 0.3, 1.5);
            SweptCircleSurface pipe = new SweptCircleSurface(spine, 1.0);
            pipe.Modify(ModOp.ReflectPlane(new Plane(new GeoPoint(0.5, 0.5, 0.5), new GeoVector(nx, ny, nz))));
            AssertSameParametrization(pipe, pipe.Clone(), new BoundingRect(0.0, 0.0, 1.0, 2.0 * System.Math.PI));
        }
    }
}
