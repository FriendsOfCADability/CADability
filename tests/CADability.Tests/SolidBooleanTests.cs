using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// Covers <see cref="Solid.Unite"/>, <see cref="Solid.Intersect"/>, <see cref="Solid.Subtract"/> and
    /// <see cref="Solid.SplitByPlane"/> against volumes that can be worked out by hand.
    /// <para>
    /// These four used to run on BRepOperation (BRepIntersection.cs, removed in version 2.0) and were reachable
    /// from no test at all, although Make3D.Union/Difference/Intersection and therefore a good deal of the public
    /// API sit on top of them. They now use BooleanOperation, the same engine the BRep regression suite exercises.
    /// </para>
    /// </summary>
    [TestClass]
    public class SolidBooleanTests
    {
        private const double Tolerance = 1e-6;

        /// <summary>An axis aligned box with one corner at <paramref name="corner"/>.</summary>
        private static Solid Box(GeoPoint corner, double dx, double dy, double dz)
        {
            return Make3D.MakeBox(corner, dx * GeoVector.XAxis, dy * GeoVector.YAxis, dz * GeoVector.ZAxis);
        }

        private static double VolumeOf(Solid solid)
        {
            return solid.Shells[0].Volume(solid.Shells[0].GetExtent(0.0).Size / 1000.0);
        }

        private static void AssertVolume(double expected, double actual, string what)
        {
            Assert.AreEqual(expected, actual, Math.Abs(expected) * Tolerance + Tolerance, what);
        }

        // Two 10-cubes sharing a 10 x 10 x 5 slab: union 1500, intersection 500, difference 500.
        private static Solid LowerBox() => Box(new GeoPoint(0, 0, 0), 10, 10, 10);
        private static Solid UpperBox() => Box(new GeoPoint(0, 0, 5), 10, 10, 10);

        [TestMethod]
        public void Unite_OverlappingBoxes_YieldsCombinedVolume()
        {
            Solid united = Solid.Unite(LowerBox(), UpperBox());

            Assert.IsNotNull(united, "the two boxes overlap, so the union must be a single solid");
            AssertVolume(1500.0, VolumeOf(united), "volume of the union");
        }

        [TestMethod]
        public void Unite_DisjointBoxes_ReturnsNull()
        {
            // Documented contract: null when the result is not exactly one solid.
            Solid united = Solid.Unite(LowerBox(), Box(new GeoPoint(100, 100, 100), 10, 10, 10));

            Assert.IsNull(united, "disjoint solids cannot be united into a single solid");
        }

        [TestMethod]
        public void Intersect_OverlappingBoxes_YieldsTheCommonSlab()
        {
            Solid[] common = Solid.Intersect(LowerBox(), UpperBox());

            Assert.AreEqual(1, common.Length, "the overlap is a single slab");
            AssertVolume(500.0, VolumeOf(common[0]), "volume of the intersection");
        }

        [TestMethod]
        public void Intersect_DisjointBoxes_YieldsNothing()
        {
            Solid[] common = Solid.Intersect(LowerBox(), Box(new GeoPoint(100, 100, 100), 10, 10, 10));

            Assert.AreEqual(0, common.Length, "disjoint solids have no common part");
        }

        [TestMethod]
        public void Subtract_OverlappingBoxes_RemovesTheCommonSlab()
        {
            Solid[] rest = Solid.Subtract(LowerBox(), UpperBox());

            Assert.AreEqual(1, rest.Length);
            AssertVolume(500.0, VolumeOf(rest[0]), "volume of the difference");
        }

        [TestMethod]
        public void Subtract_DisjointBoxes_LeavesTheFirstSolidUnchanged()
        {
            Solid[] rest = Solid.Subtract(LowerBox(), Box(new GeoPoint(100, 100, 100), 10, 10, 10));

            Assert.AreEqual(1, rest.Length, "nothing is removed, so the first solid survives");
            AssertVolume(1000.0, VolumeOf(rest[0]), "volume of the untouched solid");
        }

        [TestMethod]
        public void SplitByPlane_ThroughTheMiddle_YieldsTwoHalves()
        {
            Solid[] parts = LowerBox().SplitByPlane(new Plane(new GeoPoint(0, 0, 5), GeoVector.ZAxis));

            Assert.AreEqual(2, parts.Length, "a plane through the middle cuts the box in two");
            foreach (Solid part in parts)
            {
                AssertVolume(500.0, VolumeOf(part), "volume of a half");
            }
            AssertVolume(1000.0, parts.Sum(p => VolumeOf(p)), "the halves must add up to the whole box");
        }

        [TestMethod]
        public void SplitByPlane_OrdersThePartsBehindAndInFrontOfThePlane()
        {
            // the part behind the plane (against its normal) first, as the BRepOperation of version 1.x did
            Solid[] parts = LowerBox().SplitByPlane(new Plane(new GeoPoint(0, 0, 3), GeoVector.ZAxis));

            Assert.AreEqual(2, parts.Length);
            Assert.AreEqual(3.0, parts[0].GetExtent(0.0).Zmax, 1e-6, "the part below the plane");
            Assert.AreEqual(3.0, parts[1].GetExtent(0.0).Zmin, 1e-6, "the part above the plane");
            AssertVolume(300.0, VolumeOf(parts[0]), "volume below");
            AssertVolume(700.0, VolumeOf(parts[1]), "volume above");
        }

        [TestMethod]
        public void SplitByPlane_ThroughACylinderAtAnAngle_KeepsTheVolume()
        {
            Solid cylinder = Make3D.MakeCylinder(GeoPoint.Origin, 3 * GeoVector.XAxis, 10 * GeoVector.ZAxis);
            Solid[] parts = cylinder.SplitByPlane(new Plane(new GeoPoint(0, 0, 5), new GeoVector(1, 0, 1)));

            Assert.AreEqual(2, parts.Length);
            // The plane through the centre of the axis cuts the cylinder into two halves of the same volume. The volume of
            // a curved shell is integrated, about 1e-6 off the exact one, so the halves are compared with the cylinder.
            double whole = VolumeOf(cylinder);
            Assert.AreEqual(90 * Math.PI, whole, 90 * Math.PI * 1e-5, "volume of the cylinder");
            foreach (Solid part in parts) Assert.AreEqual(whole / 2, VolumeOf(part), whole * 1e-5, "volume of a half");
            Assert.AreEqual(whole, parts.Sum(p => VolumeOf(p)), whole * 1e-5, "the halves add up to the cylinder");
        }

        /// <summary>
        /// A plane that does not cut the solid, or only touches one of its faces, returns a single copy of the solid. The
        /// boolean operation finds no intersection there and returned nothing, so the interactive split removed the solid.
        /// </summary>
        [TestMethod]
        [DataRow(50.0)]
        [DataRow(-50.0)]
        [DataRow(10.0)]
        [DataRow(0.0)]
        public void SplitByPlane_ThatDoesNotCut_ReturnsACopy(double z)
        {
            Solid box = LowerBox();
            Solid[] parts = box.SplitByPlane(new Plane(new GeoPoint(0, 0, z), GeoVector.ZAxis));

            Assert.AreEqual(1, parts.Length);
            Assert.AreNotSame(box, parts[0]);
            Assert.AreNotSame(box.Shells[0], parts[0].Shells[0]);
            AssertVolume(1000.0, VolumeOf(parts[0]), "the whole box");
        }

        /// <summary>
        /// Solids whose bounding box is cut by a plane that misses the solid itself: a sphere, a torus and a box which is not
        /// aligned with the axes. The early exit on the bounding box does not apply there, and the boolean operations find no
        /// intersection either, so the split returned no part at all and the caller lost the solid.
        /// </summary>
        private static (Solid solid, Plane plane) MissedSolid(string what)
        {
            GeoVector diagonal = new GeoVector(1, 1, 1);
            switch (what)
            {
                case "sphere":
                    return (Make3D.MakeSphere(GeoPoint.Origin, 5), new Plane(new GeoPoint(4, 4, 4), diagonal));
                case "torus":
                    return (Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 10, 2), new Plane(new GeoPoint(9, 9, 0), new GeoVector(1, 1, 0)));
                case "rotated box":
                    Solid box = Make3D.MakeBox(new GeoPoint(-5, -5, -5), 10 * GeoVector.XAxis, 10 * GeoVector.YAxis, 10 * GeoVector.ZAxis);
                    box.Modify(ModOp.Rotate(GeoVector.ZAxis, SweepAngle.Deg(30)));
                    box.Modify(ModOp.Rotate(GeoVector.XAxis, SweepAngle.Deg(20)));
                    // just beyond the vertex which is farthest in the direction of the diagonal
                    double farthest = box.Shells[0].Vertices.Max(v => v.Position.ToVector() * diagonal.Normalized);
                    return (box, new Plane(GeoPoint.Origin + (farthest + 0.5) * diagonal.Normalized, diagonal));
                default:
                    throw new ArgumentException(what);
            }
        }

        private static bool CutsTheBoundingBox(Solid solid, Plane plane)
        {
            double[] distances = solid.GetExtent(0.0).Points.Select(p => plane.Distance(p)).ToArray();
            return distances.Min() < 0 && distances.Max() > 0;
        }

        [TestMethod]
        [DataRow("sphere")]
        [DataRow("torus")]
        [DataRow("rotated box")]
        public void SplitByPlane_ThatOnlyCutsTheBoundingBox_ReturnsACopy(string what)
        {
            (Solid solid, Plane plane) = MissedSolid(what);
            Assert.IsTrue(CutsTheBoundingBox(solid, plane), "the plane must cut the bounding box, or the test misses its case");
            double volume = VolumeOf(solid);

            Solid[] parts = solid.SplitByPlane(plane);

            Assert.AreEqual(1, parts.Length, "a plane that misses the " + what + " returns a single copy of it");
            Assert.AreNotSame(solid, parts[0]);
            // the volume of a curved shell is integrated, and for the torus two integrations differ by about 2e-5
            Assert.AreEqual(volume, VolumeOf(parts[0]), volume * 1e-4, "the whole " + what);
        }

        [TestMethod]
        [DataRow("sphere")]
        [DataRow("torus")]
        [DataRow("rotated box")]
        public void SplitByPlane_ThatOnlyCutsTheBoundingBox_PutsTheShellOnItsSide(string what)
        {
            (Solid solid, Plane plane) = MissedSolid(what);
            Shell shell = solid.Shells[0];
            (Shell[] upper, Shell[] lower) = BooleanOperation.SplitByPlane(shell, plane);
            Assert.AreEqual(1, upper.Length, "behind the plane");
            Assert.AreEqual(0, lower.Length);
            Plane reversed = new Plane(plane.Location, -plane.Normal);
            (upper, lower) = BooleanOperation.SplitByPlane(shell, reversed);
            Assert.AreEqual(0, upper.Length);
            Assert.AreEqual(1, lower.Length, "in front of the plane");
        }

        [TestMethod]
        public void SplitByPlane_ThatDoesNotCut_PutsTheShellOnItsSide()
        {
            Shell shell = LowerBox().Shells[0];
            (Shell[] upper, Shell[] lower) = BooleanOperation.SplitByPlane(shell, new Plane(new GeoPoint(0, 0, 50), GeoVector.ZAxis));
            Assert.AreEqual(1, upper.Length, "behind the plane");
            Assert.AreEqual(0, lower.Length);
            (upper, lower) = BooleanOperation.SplitByPlane(shell, new Plane(new GeoPoint(0, 0, -50), GeoVector.ZAxis));
            Assert.AreEqual(0, upper.Length);
            Assert.AreEqual(1, lower.Length, "in front of the plane");
        }
    }
}
