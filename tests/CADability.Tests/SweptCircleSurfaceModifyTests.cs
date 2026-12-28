using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// Modifying a <see cref="SweptCircleSurface"/> (the surface of a fillet) must keep the uv parametrization, because the 2d
    /// curves of the edges are not recalculated (ported from ShapeIt 2ce166b). GetModified used to recalculate the normal which
    /// orients the circles from the spine, and a reflection reversed the sense of rotation of the circles: rotated or
    /// reflected solids with fillets became inconsistent and had a wrong volume.
    /// </summary>
    [TestClass]
    public class SweptCircleSurfaceModifyTests
    {
        private static ModOp Modification(string name)
        {
            switch (name)
            {
                case "rotate": return ModOp.Rotate(new GeoVector(1, 2, 3), new SweepAngle(0.6));
                case "rotate 180": return ModOp.Rotate(GeoVector.XAxis, SweepAngle.Opposite);
                case "reflect": return ModOp.ReflectPlane(new Plane(new GeoPoint(1, 2, 3), new GeoVector(1, 2, -1)));
                case "scale": return ModOp.Scale(new GeoPoint(1, 2, 3), 2.0);
                case "point reflection": return ModOp.Scale(GeoPoint.Origin, -1.3);
                default: throw new ArgumentException(name);
            }
        }

        private static void AssertSamePoints(ISurface original, ISurface modified, ModOp m, string what)
        {
            double maxDist = 0.0;
            for (int i = 0; i <= 10; ++i)
            {
                for (int j = 0; j <= 10; ++j)
                {
                    GeoPoint2D uv = new GeoPoint2D(i / 10.0, 2.0 * Math.PI * j / 10.0);
                    maxDist = Math.Max(maxDist, (m * original.PointAt(uv)) | modified.PointAt(uv));
                }
            }
            Assert.IsTrue(maxDist < 1e-9, $"{what}: points moved in uv by {maxDist}");
        }

        [TestMethod]
        [DataRow("rotate")]
        [DataRow("rotate 180")]
        [DataRow("reflect")]
        [DataRow("scale")]
        [DataRow("point reflection")]
        public void ModifyCloneAndGetModifiedKeepTheParametrization(string name)
        {
            ModOp m = Modification(name);
            Ellipse spine = Ellipse.Construct();
            spine.SetEllipseCenterAxis(new GeoPoint(5, -3, 2), new GeoVector(30, 0, 10), new GeoVector(0, 20, 0));
            foreach (double radius in new[] { 3.0, -3.0 })
            {
                SweptCircleSurface surface = new SweptCircleSurface(spine, radius);
                AssertSamePoints(surface, surface.GetModified(m), m, "GetModified");
                ISurface modified = surface.Clone();
                modified.Modify(m);
                AssertSamePoints(surface, modified, m, "Modify");
                AssertSamePoints(surface, modified.Clone(), m, "Clone after Modify");
            }
        }

        /// <summary>
        /// A vertical cylinder united with a tilted one, the concave intersection edges with a fillet.
        /// </summary>
        private static readonly Lazy<Solid> filleted = new Lazy<Solid>(() =>
        {
            Solid vertical = Make3D.MakeCylinder(GeoPoint.Origin, new GeoVector(25, 0, 0), new GeoVector(0, 0, 70));
            Solid tilted = Make3D.MakeCylinder(new GeoPoint(20, 10, 5), new GeoVector(20, 0, 0), new GeoVector(0, -22, 70));
            Shell shell = Solid.Unite(vertical, tilted).Shells[0];
            Edge[] edges = shell.Edges.Where(e => e.SecondaryFace != null
                && e.PrimaryFace.Surface is CylindricalSurface c1 && e.SecondaryFace.Surface is CylindricalSurface c2
                && Math.Abs(c1.RadiusX - c2.RadiusX) > 1.0).ToArray();
            Shell rounded = shell.RoundEdges(edges, 4.0);
            Assert.IsNotNull(rounded, "the fillet");
            Assert.IsTrue(rounded.Faces.Any(f => f.Surface is SweptCircleSurface), "a fillet surface along a general curve");
            Assert.IsTrue(rounded.CheckConsistency(), "the solid is consistent before it is modified");
            return Solid.MakeSolid(rounded);
        });

        private static Solid Modified(string name, out double expectedVolume, out double precision)
        {
            Solid solid;
            lock (filleted) solid = (Solid)filleted.Value.Clone();
            precision = 1e-5 * solid.GetExtent(0).Size;
            ModOp m = Modification(name);
            expectedVolume = Math.Abs(m.Determinant) * solid.Volume(precision);
            precision *= m.Factor;
            solid.Modify(m);
            return solid;
        }

        [TestMethod]
        [DataRow("rotate")]
        [DataRow("rotate 180")]
        [DataRow("reflect")]
        [DataRow("scale")]
        [DataRow("point reflection")]
        public void ModifiedSolidWithFilletStaysConsistent(string name)
        {
            Solid modified = Modified(name, out double expected, out double precision);
            Shell shell = modified.Shells[0];
            Assert.IsTrue(shell.CheckConsistency(), "consistent");
            Assert.AreEqual(0, shell.OpenEdgesExceptPoles.Length, "open edges");
            Assert.AreEqual(expected, modified.Volume(precision), 1e-6 * expected, "volume");
        }

        /// <summary>
        /// A reflection makes the radius of the pipe negative: boolean operations must still work with it. A box cuts through
        /// the fillet, both parts together are the solid.
        /// </summary>
        [TestMethod]
        [DataRow("rotate")]
        [DataRow("reflect")]
        public void ModifiedSolidWithFilletCanBeCut(string name)
        {
            Solid modified = Modified(name, out double expected, out double precision);
            BoundingBox ext = modified.GetExtent(0);
            GeoPoint corner = new GeoPoint(ext.Xmin - 10, ext.Ymin - 10, ext.Zmin - 10);
            Solid box = Make3D.MakeBox(corner, (ext.Xmax - ext.Xmin + 20) * GeoVector.XAxis, (ext.Ymax - ext.Ymin + 20) * GeoVector.YAxis, (0.45 * (ext.Zmax - ext.Zmin) + 10) * GeoVector.ZAxis);
            Solid[] outside = Solid.Subtract((Solid)modified.Clone(), (Solid)box.Clone());
            Solid[] inside = Solid.Intersect((Solid)modified.Clone(), (Solid)box.Clone());
            Assert.IsTrue(outside.Length > 0 && inside.Length > 0, "both parts");
            Assert.AreEqual(expected, outside.Sum(s => s.Volume(precision)) + inside.Sum(s => s.Volume(precision)), 1e-5 * expected);
        }
    }
}
