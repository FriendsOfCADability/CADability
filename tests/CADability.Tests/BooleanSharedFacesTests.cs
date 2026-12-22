using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// Boolean operations of solids which share faces: a solid and a part of it which lies against its faces from the
    /// inside, and two solids which lie against each other with a face, where one of them passes through that face into
    /// the other one. Found with the wall of <c>ShellExtensions.Thicken</c> of an open shell (#683), which is the union
    /// of the prisms over the faces of the sheet: each prism shares faces with the wall, and the two sides of the wall
    /// share the faces of the sheet. All expected volumes are exact.
    /// </summary>
    [TestClass]
    public class BooleanSharedFacesTests
    {
        private const double Tolerance = 1e-3;

        private static Solid Box(double x0, double y0, double z0, double x1, double y1, double z1)
            => Make3D.MakeBox(new GeoPoint(x0, y0, z0), (x1 - x0) * GeoVector.XAxis, (y1 - y0) * GeoVector.YAxis, (z1 - z0) * GeoVector.ZAxis);

        /// <summary>The volume of the result of the operation, which must be a single solid, or 0 for an empty result.</summary>
        private static double Volume(Solid first, Solid second, BooleanOperation.Operation operation, string message)
        {
            BooleanOperation bo = new BooleanOperation();
            bo.SetShells(first.Shells[0].Clone() as Shell, second.Shells[0].Clone() as Shell, operation);
            Shell[] res = bo.Execute();
            Assert.IsTrue(res.Length <= 1, $"{message}: {res.Length} solids");
            if (res.Length == 0) return 0.0;
            Assert.IsFalse(res[0].HasOpenEdgesExceptPoles(), $"{message}: open edges");
            return res[0].Volume(1e-6);
        }

        /// <summary>Union and intersection, in both orders, of a solid and a part of it which shares faces with it.</summary>
        private static void AssertContainedPart(Solid whole, Solid part, double wholeVolume, double partVolume, string name)
        {
            Assert.AreEqual(wholeVolume, whole.Volume(1e-6), Tolerance, $"{name}: the whole");
            Assert.AreEqual(partVolume, part.Volume(1e-6), Tolerance, $"{name}: the part");
            Assert.AreEqual(wholeVolume, Volume(whole, part, BooleanOperation.Operation.union, $"{name}: whole ∪ part"), Tolerance, $"{name}: whole ∪ part");
            Assert.AreEqual(wholeVolume, Volume(part, whole, BooleanOperation.Operation.union, $"{name}: part ∪ whole"), Tolerance, $"{name}: part ∪ whole");
            Assert.AreEqual(partVolume, Volume(whole, part, BooleanOperation.Operation.intersection, $"{name}: whole ∩ part"), Tolerance, $"{name}: whole ∩ part");
            Assert.AreEqual(partVolume, Volume(part, whole, BooleanOperation.Operation.intersection, $"{name}: part ∩ whole"), Tolerance, $"{name}: part ∩ whole");
            Assert.AreEqual(wholeVolume - partVolume, Volume(whole, part, BooleanOperation.Operation.difference, $"{name}: whole - part"), Tolerance, $"{name}: whole - part");
            Assert.AreEqual(0.0, Volume(part, whole, BooleanOperation.Operation.difference, $"{name}: part - whole"), Tolerance, $"{name}: part - whole");
        }

        /// <summary>The half of <paramref name="solid"/> with y ≥ <paramref name="y"/>.</summary>
        private static Solid Half(Solid solid, double y)
        {
            Solid[] half = Make3D.Intersection(solid, Box(-50, y, -50, 50, 50, 50));
            Assert.AreEqual(1, half.Length, "the half");
            return half[0];
        }

        /// <summary>
        /// The half of a tube: its cylinders are the halves of those of the tube, which touch the other halves only along
        /// the seams. They were taken as overlapping as well, the other halves were lost, and the union was empty.
        /// </summary>
        [TestMethod]
        public void a_tube_and_its_half()
        {
            Solid outer = Make3D.MakeCylinder(GeoPoint.Origin, 12 * GeoVector.XAxis, 20 * GeoVector.ZAxis);
            Solid inner = Make3D.MakeCylinder(new GeoPoint(0, 0, -1), 10 * GeoVector.XAxis, 22 * GeoVector.ZAxis);
            Solid[] tube = Make3D.Difference(outer, inner);
            Assert.AreEqual(1, tube.Length, "the tube");
            double volume = Math.PI * (12 * 12 - 10 * 10) * 20;
            AssertContainedPart(tube[0], Half(tube[0], 0), volume, volume / 2, "tube");
        }

        /// <summary>
        /// The half of a cone: besides the halves of the mantle, the triangle through the axis of the half cone has the same
        /// vertices as the half of the mantle. It was taken for the same face (the inner point of the triangle, projected
        /// onto the cone, lies inside the half mantle) and discarded, the intersection was empty.
        /// </summary>
        [TestMethod]
        public void a_cone_and_its_half()
        {
            Solid cone = Make3D.MakeCone(GeoPoint.Origin, GeoVector.XAxis, 20 * GeoVector.ZAxis, 10, 0);
            double volume = Math.PI * 10 * 10 * 20 / 3;
            AssertContainedPart(cone, Half(cone, 0), volume, volume / 2, "cone");
        }

        /// <summary>
        /// The wall of an open box (10 x 20 x 30 without its top, made 2 thick to the outside) and the slab over its
        /// bottom: the sides of the slab lie in the planes of the inner sides of the wall and end at the edges where these
        /// meet the cylinders of the rounded edges. The slab ended where the inner sides of the wall begin, the result
        /// continued into the wrong face there and was not closed.
        /// </summary>
        [TestMethod]
        public void the_wall_of_an_open_box_and_the_slab_over_its_bottom()
        {
            Solid box = Box(1, 2, 3, 11, 22, 33);
            Face[] sides = box.Shells[0].Faces.Where(f => !(f.Surface is PlaneSurface && f.Surface.GetNormal(f.Domain.GetCenter()).z > 0.5))
                .Select(f => f.Clone() as Face).ToArray();
            Shell[] sheet = Make3D.SewFaces(sides);
            Assert.AreEqual(1, sheet.Length, "the open box");
            Shell[] wall = sheet[0].Thicken(2, 0);
            Assert.AreEqual(1, wall.Length, "the wall");
            // the faces 2 thick, the quarter cylinders along the 8 edges (180 long), the octants of spheres at the 4 lower corners
            double volume = 2 * (10 * 20 + 2 * 10 * 30 + 2 * 20 * 30) + Math.PI * 2 * 2 / 4 * 180 + 4 * Math.PI * 2 * 2 * 2 / 6;
            AssertContainedPart(Solid.MakeSolid(wall[0]), Box(1, 2, 1, 11, 22, 3), volume, 400, "box");
        }

        /// <summary>
        /// The wall of a cup (a cylinder of radius 10 and height 20 without its top, made 2 thick to the outside) and the
        /// halves of the ring between its cylinders: the same as <see cref="a_tube_and_its_half"/>, with the torus of the
        /// rounded bottom edge next to the halves.
        /// </summary>
        [TestMethod]
        public void the_wall_of_a_cup_and_the_half_of_its_ring()
        {
            Solid cylinder = Make3D.MakeCylinder(new GeoPoint(1, 2, 3), 10 * GeoVector.XAxis, 20 * GeoVector.ZAxis);
            Face[] sides = cylinder.Shells[0].Faces.Where(f => !(f.Surface is PlaneSurface && f.Surface.GetNormal(f.Domain.GetCenter()).z > 0.5))
                .Select(f => f.Clone() as Face).ToArray();
            Shell[] sheet = Make3D.SewFaces(sides);
            Assert.AreEqual(1, sheet.Length, "the cup");
            Shell[] wall = sheet[0].Thicken(2, 0);
            Assert.AreEqual(1, wall.Length, "the wall");
            // the mantle and the bottom 2 thick, the quarter torus at the bottom edge (Pappus: the quarter circle of radius 2
            // with its centroid at 10 + 8 / (3π) from the axis)
            double volume = Math.PI * (12 * 12 - 10 * 10) * 20 + Math.PI * 10 * 10 * 2 + Math.PI * 2 * 2 / 4 * 2 * Math.PI * (10 + 8 / (3 * Math.PI));
            Solid outer = Make3D.MakeCylinder(new GeoPoint(1, 2, 3), 12 * GeoVector.XAxis, 20 * GeoVector.ZAxis);
            Solid inner = Make3D.MakeCylinder(new GeoPoint(1, 2, 2), 10 * GeoVector.XAxis, 22 * GeoVector.ZAxis);
            Solid[] ring = Make3D.Difference(outer, inner);
            Assert.AreEqual(1, ring.Length, "the ring");
            AssertContainedPart(Solid.MakeSolid(wall[0]), Half(ring[0], 2), volume, Math.PI * (12 * 12 - 10 * 10) * 10, "cup");
        }

        /// <summary>
        /// A cube 10 x 10 x 10 on a slab 10 x 10 x 5 below it, which has a pin 1 x 1 that reaches 1 into the cube: the
        /// top of the slab lies against the bottom of the cube except where the pin passes through. Where an edge of the
        /// hole for the pin, which removes the part of the bottom of the cube covered by the slab, and the intersection
        /// edge of a side of the pin with the bottom lay reverse on each other, both were removed, and the bottom of the
        /// cube remained whole: the union and the differences returned the first solid unchanged. With the pin inside the
        /// face nothing is trimmed at all, and the top of the pin, cut off by its discarded sides, made the union empty.
        /// </summary>
        [TestMethod]
        [DataRow(0.0, 0.0, "at a corner")]
        [DataRow(4.0, 0.0, "at an edge")]
        [DataRow(4.0, 4.0, "inside")]
        public void a_cube_on_a_slab_with_a_pin_into_the_cube(double x, double y, string where)
        {
            Solid cube = Box(0, 0, 0, 10, 10, 10);
            Solid slab = Make3D.Union(Box(0, 0, -5, 10, 10, 0), Box(x, y, -5, x + 1, y + 1, 1));
            Assert.AreEqual(501, slab.Volume(1e-6), Tolerance, "the slab");
            Assert.AreEqual(1500, Volume(cube, slab, BooleanOperation.Operation.union, where), Tolerance, $"{where}: cube ∪ slab");
            Assert.AreEqual(1500, Volume(slab, cube, BooleanOperation.Operation.union, where), Tolerance, $"{where}: slab ∪ cube");
            Assert.AreEqual(1, Volume(cube, slab, BooleanOperation.Operation.intersection, where), Tolerance, $"{where}: cube ∩ slab");
            Assert.AreEqual(1, Volume(slab, cube, BooleanOperation.Operation.intersection, where), Tolerance, $"{where}: slab ∩ cube");
            Assert.AreEqual(999, Volume(cube, slab, BooleanOperation.Operation.difference, where), Tolerance, $"{where}: cube - slab");
            Assert.AreEqual(500, Volume(slab, cube, BooleanOperation.Operation.difference, where), Tolerance, $"{where}: slab - cube");
        }
    }
}
