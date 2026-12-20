using CADability.GeoObject;
using System.Linq;

namespace CADability.Tests
{
    /// <summary>
    /// Two spheres intersect in a circle. There was no exact solution for that, the general surface intersection
    /// approximated the circle, and building the tetraeder hull of the approximation did not end within minutes, e.g. for
    /// the union of two spheres of radius 5 whose centers are 6 apart. Where the general intersection did return, the
    /// booleans were often empty.
    /// </summary>
    [TestClass]
    public class SphereBooleanTests
    {
        private static Solid Sphere(GeoPoint center, double radius, GeoVector rotationAxis, double degrees)
        {
            Solid sphere = Make3D.MakeSphere(center, radius);
            if (degrees != 0.0) sphere.Modify(ModOp.Rotate(center, rotationAxis, SweepAngle.Deg(degrees)));
            return sphere;
        }

        /// <summary>The volume of the lens two intersecting spheres have in common.</summary>
        private static double Lens(double r1, double r2, double d)
            => Math.PI * Math.Pow(r1 + r2 - d, 2) * (d * d + 2 * d * r2 - 3 * r2 * r2 + 2 * d * r1 + 6 * r2 * r1 - 3 * r1 * r1) / (12 * d);

        private static T WithinAMinute<T>(Func<T> operation, string what)
        {
            Task<T> task = Task.Factory.StartNew(operation, TaskCreationOptions.LongRunning);
            Assert.IsTrue(task.Wait(60000), what + " did not return within a minute");
            return task.Result;
        }

        /// <summary>
        /// The volume of the triangulation at 1e-3 must be right to 1e-4, the integrated volume to 2e-6. The unions of spheres
        /// with offset axes were 0.03 to 0.05 % off, which the old tolerance of 2e-3 did not notice.
        /// </summary>
        private static void AssertSolid(Solid solid, double volume, string what)
        {
            Assert.IsNotNull(solid, what);
            Assert.AreEqual(0, solid.Shells[0].OpenEdgesExceptPoles.Length, what + ": open edges");
            Assert.AreEqual(volume, solid.Volume(1e-3), volume * 1e-4, what + ": volume");
            Assert.AreEqual(volume, solid.Shells.Sum(sh => ShellMetrics.IntegratedVolume(sh)), volume * 2e-6, what + ": integrated volume");
        }

        [DataTestMethod]
        [DataRow(0.0, 0.0, 6.0, 5.0, 0.0, 0.0, 1.0, 0.0, DisplayName = "coaxial, the seams in the same plane")]
        [DataRow(0.0, 0.0, 6.0, 5.0, 0.0, 0.0, 1.0, 30.0, DisplayName = "coaxial, the seams turned against each other")]
        [DataRow(0.0, 0.0, 6.0, 5.0, 1.0, 0.3, 0.2, 30.0, DisplayName = "coaxial, the second sphere tilted")]
        [DataRow(2.0, 1.0, 5.0, 5.0, 0.0, 0.0, 1.0, 0.0, DisplayName = "axes offset, the seams parallel")]
        [DataRow(2.0, 1.0, 5.0, 5.0, 1.0, 0.3, 0.2, 70.0, DisplayName = "axes offset")]
        [DataRow(1.0, 2.0, 6.0, 3.0, 0.0, 0.0, 1.0, 0.0, DisplayName = "different radii")]
        // the seams of both spheres lie in the plane y == 0 and cross each other on the intersection circle: the parts of the seams
        // between the crossing points connect the same vertices, but they are different curves, not a common edge of both faces
        [DataRow(6.0, 0.0, 0.5, 5.0, 0.0, 0.0, 1.0, 0.0, DisplayName = "side by side, the seams cross on the circle")]
        [DataRow(6.0, 0.0, 0.0, 5.0, 0.0, 0.0, 1.0, 0.0, DisplayName = "side by side, the seams cross on the circle, the centers on the equator")]
        // the circle crosses no edge, it lies inside one face of each sphere
        [DataRow(0.0, 6.0, 0.5, 5.0, 0.0, 0.0, 1.0, 0.0, DisplayName = "side by side, the circle inside a face")]
        public void two_spheres_can_be_united_intersected_and_subtracted(double x, double y, double z, double radius, double ax, double ay, double az, double degrees)
        {
            GeoPoint center = new GeoPoint(x, y, z);
            Solid A() => Sphere(GeoPoint.Origin, 5.0, GeoVector.ZAxis, 0.0);
            Solid B() => Sphere(center, radius, new GeoVector(ax, ay, az), degrees);
            double va = 4.0 / 3.0 * Math.PI * 125.0, vb = 4.0 / 3.0 * Math.PI * radius * radius * radius;
            double lens = Lens(5.0, radius, center.ToVector().Length);

            AssertSolid(WithinAMinute(() => Solid.Unite(A(), B()), "union"), va + vb - lens, "union");
            AssertSolid(WithinAMinute(() => Solid.Intersect(A(), B()), "intersection").Single(), lens, "intersection");
            AssertSolid(WithinAMinute(() => Solid.Subtract(A(), B()), "difference").Single(), va - lens, "a - b");
            AssertSolid(WithinAMinute(() => Solid.Subtract(B(), A()), "difference").Single(), vb - lens, "b - a");
        }

        [TestMethod]
        public void tilted_spheres_can_be_united()
        {
            Solid A() => Sphere(GeoPoint.Origin, 5.0, new GeoVector(1, 1, 1), 40.0);
            Solid B() => Sphere(new GeoPoint(0, 0, 6), 5.0, GeoVector.ZAxis, 0.0);
            double va = 4.0 / 3.0 * Math.PI * 125.0, lens = Lens(5.0, 5.0, 6.0);
            AssertSolid(WithinAMinute(() => Solid.Unite(A(), B()), "union"), 2 * va - lens, "union");
            AssertSolid(WithinAMinute(() => Solid.Intersect(A(), B()), "intersection").Single(), lens, "intersection");
        }

        [TestMethod]
        public void spheres_that_do_not_cross_have_no_intersection_curve()
        {
            SphericalSurface a = (SphericalSurface)Make3D.MakeSphere(GeoPoint.Origin, 5).Shells[0].Faces[0].Surface;
            foreach ((GeoPoint c, double r) in new[] { (new GeoPoint(20, 0, 0), 5.0), (new GeoPoint(10, 0, 0), 5.0), (new GeoPoint(1, 0, 0), 2.0), (GeoPoint.Origin, 3.0) })
            {
                SphericalSurface b = (SphericalSurface)Make3D.MakeSphere(c, r).Shells[0].Faces[0].Surface;
                BoundingRect all = new BoundingRect(0, -Math.PI / 2, 2 * Math.PI, Math.PI / 2);
                Assert.AreEqual(0, a.GetDualSurfaceCurves(all, b, all, null, null).Length, $"apart, touching, inside or concentric: {c} {r}");
            }
        }

        /// <summary>
        /// Two spheres on the same centre whose radii differ by less than the precision of the operation are taken as
        /// coincident, and the difference is at most the shell between a half of each, 1.6e-4 for radii of 5 and 5 - 1e-6.
        /// <see cref="BooleanOperation"/> decides by the sign of the volume of that shell which of the two differences it
        /// belongs to, from a mesh that is off the spheres by more than the 1e-6 between them: the meshes of the two faces
        /// must not decide it. With the wrong sign the smaller sphere minus the bigger one was a solid with a negative volume.
        /// </summary>
        [TestMethod]
        [DataRow(1e-6)]
        [DataRow(3e-7)]
        [DataRow(1e-7)]
        public void the_smaller_of_two_nearly_identical_spheres_minus_the_bigger_one_is_empty(double difference)
        {
            Solid[] smallMinusBig = Solid.Subtract(Make3D.MakeSphere(GeoPoint.Origin, 5.0 - difference), Make3D.MakeSphere(GeoPoint.Origin, 5.0));
            Assert.IsTrue(smallMinusBig == null || smallMinusBig.Length == 0, "the smaller sphere minus the bigger one is not empty");
            Solid[] bigMinusSmall = Solid.Subtract(Make3D.MakeSphere(GeoPoint.Origin, 5.0), Make3D.MakeSphere(GeoPoint.Origin, 5.0 - difference));
            double shell = 4.0 * Math.PI * 25.0 * difference; // the whole shell between the spheres
            double volume = bigMinusSmall == null ? 0.0 : bigMinusSmall.Sum(solid => solid.Volume(1e-4));
            Assert.IsTrue(volume > 0.0 && volume < 1.1 * shell, $"the bigger sphere minus the smaller one has the volume {volume}, the shell between them {shell}");
        }
    }
}
