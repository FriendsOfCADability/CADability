using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// Boolean operations of solids whose faces lie very close to each other, reduced from issue #168
    /// ("Solid.Substract returns null on large objects"). The data of the issue is tested in
    /// <see cref="IssueFilesRegressionTests"/>, these are the two effects it consists of, built from scratch.
    /// </summary>
    [TestClass]
    public class BooleanNearlyCoincidentTests
    {
        private static Solid Box(double x, double y, double z, double dx, double dy, double dz)
            => Make3D.MakeBox(new GeoPoint(x, y, z), dx * GeoVector.XAxis, dy * GeoVector.YAxis, dz * GeoVector.ZAxis);

        /// <summary>
        /// A bar of 40 x 20 along y from 0 to <paramref name="length"/>, its edge along y at x == 0, z == 0 is rounded with radius 3.
        /// </summary>
        private static Solid FilletBar(double length)
        {
            const double r = 3.0;
            Plane xz = new Plane(GeoPoint.Origin, GeoVector.XAxis, GeoVector.ZAxis);
            Ellipse arc = Ellipse.Construct();
            arc.SetArc3Points(new GeoPoint(0, 0, r), new GeoPoint(r - r * Math.Sqrt(0.5), 0, r - r * Math.Sqrt(0.5)), new GeoPoint(r, 0, 0), xz);
            GeoObject.Path outline = GeoObject.Path.Construct();
            outline.Set(new ICurve[] {
                Line.TwoPoints(new GeoPoint(r, 0, 0), new GeoPoint(40, 0, 0)),
                Line.TwoPoints(new GeoPoint(40, 0, 0), new GeoPoint(40, 0, 20)),
                Line.TwoPoints(new GeoPoint(40, 0, 20), new GeoPoint(0, 0, 20)),
                Line.TwoPoints(new GeoPoint(0, 0, 20), new GeoPoint(0, 0, r)),
                arc });
            Face profile = Face.MakeFace(new GeoObjectList(outline));
            return Make3D.MakePrism(profile, length * GeoVector.YAxis, null) as Solid;
        }

        private static Solid Single(Solid[] result, string what)
        {
            Assert.IsNotNull(result, what);
            Assert.AreEqual(1, result.Length, what + ": number of solids");
            Shell shell = result[0].Shells[0];
            Assert.AreEqual(0, shell.OpenEdges.Length, what + ": open edges");
            foreach (Face face in shell.Faces) Assert.IsTrue(face.CheckConsistency(), what + ": inconsistent face");
            return result[0];
        }

        /// <summary>
        /// Checks a - b, b - a and a * b against the volume of the common part.
        /// </summary>
        private static void AssertBooleans(Solid a, Solid b, double common, double tolerance)
        {
            double va = a.Volume(1e-3), vb = b.Volume(1e-3);
            Assert.AreEqual(common, Single(Solid.Intersect(a, b), "a * b").Volume(1e-3), tolerance, "a * b");
            Assert.AreEqual(va - common, Single(Solid.Subtract(a, b), "a - b").Volume(1e-3), tolerance, "a - b");
            Assert.AreEqual(vb - common, Single(Solid.Subtract(b, a), "b - a").Volume(1e-3), tolerance, "b - a");
        }

        /// <summary>
        /// The precision of the operation used to be 1e-6 of the size of both solids together. With a bar of 3000 it was
        /// 3e-3, so a face 2.5e-3 away from the bar's face vanished, and the results were empty. A bar of 100 always worked.
        /// </summary>
        [DataTestMethod]
        [DataRow(2.5e-3)]
        [DataRow(1e-3)]
        // within the precision (1.4e-4): the faces between the two parallel faces left a sliver of open edges, which were only
        // connected within Precision.eps, and bar - box was empty (issue #457)
        [DataRow(1e-5)]
        [DataRow(-1e-5)]
        public void a_face_close_to_a_face_of_a_long_bar_is_kept(double gap)
        {
            Solid bar = Box(0, 0, 0, 40, 3000, 80);
            Solid box = Box(-gap, -50, 10, 20 + gap, 80, 40); // its face at x == -gap is parallel to the bar's face at x == 0
            // within the precision, the box may also be taken as touching the bar: a slab of the contact area (30 x 40) and gap thick
            AssertBooleans(box, bar, 20 * 30 * 40, 0.01 + 1200 * Math.Abs(gap));
        }

        /// <summary>
        /// The bottom of the box lies (almost) in the bottom plane of the bar, which is tangent to the rounded edge. 1e-7 above
        /// that plane, the bottom edge of the box enters the cylinder and leaves it again sqrt(2 * 3 * 1e-7) == 7.7e-4 further on,
        /// i.e. the intersection point of the box edge and the rounded face moved 7.7e-4 away from the tangent edge, while the
        /// intersection of the two surfaces, which are tangential within the precision, was the tangent line. The two did not
        /// match, an intersection edge was missing, and box - bar was empty.
        /// </summary>
        [DataTestMethod]
        [DataRow(0.0, 1e-7)]
        [DataRow(0.0, 3e-7)]
        [DataRow(0.0, 1e-6)]
        [DataRow(3e-8, 0.0)]
        [DataRow(3e-8, 3e-7)]
        [DataRow(3e-8, -3e-7)]
        [DataRow(3e-8, 1e-6)]
        // below the tangent plane the box does not cut the rounding, and 1e-5 above it, the cut is too far from the tangent edge to
        // be moved onto it: the bottom of the box was not split along the tangent edge, box - bar was empty (issue #400)
        [DataRow(0.0, -1e-7)]
        [DataRow(0.0, -3e-7)]
        [DataRow(0.0, 1e-5)]
        [DataRow(3e-8, 1e-5)]
        // 1e-6 and 1e-5 below the plane: the quarter circle at the end of the rounding ends tangentially 1e-6 above the bottom of the
        // box, and the bottom edges of the box pass the tangent edge 1e-6 below it, neither cuts the other face, and box - bar was
        // empty (issue #457)
        [DataRow(0.0, -1e-6)]
        [DataRow(0.0, -1e-5)]
        [DataRow(3e-8, -1e-5)]
        public void a_box_nearly_on_the_tangent_plane_of_a_rounded_edge(double tilt, double dz)
        {
            Solid bar = FilletBar(100);
            Solid box = Box(-1, -50, dz, 21, 80, 10);
            if (tilt != 0.0) box.Modify(ModOp.Rotate(new GeoPoint(0, -10, dz), GeoVector.XAxis, new SweepAngle(tilt)));
            // the common part is 20 x 10 of the profile, without the corner outside the rounding, and 30 long
            double common = 30 * (200 - (9 - 9 * Math.PI / 4));
            // within the precision of the operation (1.1e-4), the box may also be taken as lying on the plane: a slab of the
            // contact area (20 x 30) and dz thick. Its bottom is then moved into the plane while its top stays where it is,
            // which makes another such slab (the edges of the result lie on the surfaces of both of their faces)
            AssertBooleans(box, bar, common, 1e-3 + 1200 * Math.Abs(dz));
        }

        private static double VolumeOf(Solid[] result, string what)
        {
            Assert.IsNotNull(result, what);
            foreach (Solid solid in result) Assert.AreEqual(0, solid.Shells[0].OpenEdges.Length, what + ": open edges");
            return result.Sum(s => s.Volume(1e-4));
        }

        /// <summary>
        /// A cylinder of radius 5 lying on a cube of 10, reaching into it by less than the precision (about 1.7e-5). The top edges of the
        /// cube cut the cylinder twice, sqrt(2 * 5 * depth) on both sides of the line where they touch, and on two different faces,
        /// because the seam of the cylinder lies on that line. The surfaces of the top face and the cylinder are tangent within the
        /// precision, their intersection is that line, and the points could not be connected: both differences were empty
        /// (issue #457). The grazing points are dropped now, the cylinder is taken as lying on the cube.
        /// </summary>
        [DataTestMethod]
        [DataRow(1e-7)]
        [DataRow(3e-7)]
        [DataRow(1e-6)]
        public void a_cylinder_reaching_into_a_face_by_less_than_the_precision_lies_on_it(double depth)
        {
            Solid cube = Box(0, 0, 0, 10, 10, 10);
            Solid cylinder = Make3D.MakeCylinder(new GeoPoint(-5, 5, 15 - depth), 5 * GeoVector.ZAxis, 20 * GeoVector.XAxis);
            double segment = 10 * Math.Sqrt(2 * 5 * depth) * depth * 4.0 / 3.0; // the common part, at most
            Assert.AreEqual(1000.0, VolumeOf(Solid.Subtract(cube, cylinder), "cube - cylinder"), segment + 1e-6, "cube - cylinder");
            Assert.AreEqual(500 * Math.PI, VolumeOf(Solid.Subtract(cylinder, cube), "cylinder - cube"), segment + 1e-6, "cylinder - cube");
            Assert.AreEqual(0.0, VolumeOf(Solid.Intersect(cube, cylinder), "cube * cylinder"), segment + 1e-6, "cube * cylinder");
        }

        /// <summary>
        /// A cylinder of radius 3 inside a cube of 10, on its bottom, reaching through it by 1e-6. The circles at the ends of the
        /// cylinder graze the bottom twice, each of the two points on one half of the circle, which is split at the seam on the bottom
        /// (issue #457).
        /// </summary>
        [TestMethod]
        public void a_cylinder_inside_a_cube_reaching_through_its_bottom_by_less_than_the_precision()
        {
            Solid cube = Box(0, 0, 0, 10, 10, 10);
            Solid cylinder = Make3D.MakeCylinder(new GeoPoint(2, 5, 3 - 1e-6), 3 * GeoVector.ZAxis, 6 * GeoVector.XAxis);
            Assert.AreEqual(54 * Math.PI, VolumeOf(Solid.Intersect(cube, cylinder), "cube * cylinder"), 1e-4, "cube * cylinder");
        }

        /// <summary>
        /// A box reaching into the top face of a cube by less than the precision of the operation (about 1.7e-5 here) touches it.
        /// No face of either solid was left over, and the test, whether one solid contains the other, took a vertex of the box
        /// 1e-7 below the top face for a point not on the cube, because the extent of the planar face had no thickness: the
        /// intersection was the whole box (issue #400, found by tests/CADability.BooleanSweep).
        /// </summary>
        [DataTestMethod]
        [DataRow(1e-7)]
        [DataRow(1e-6)]
        [DataRow(1e-5)]
        public void a_box_reaching_into_a_face_by_less_than_the_precision_touches_it(double depth)
        {
            Solid cube = Box(0, 0, 0, 10, 10, 10);
            Solid box = Box(2, 2, 10 - depth, 6, 6, 5);
            Assert.AreEqual(0.0, VolumeOf(Solid.Intersect(cube, box), "cube * box"), 36 * depth + 1e-6, "cube * box");
            Assert.AreEqual(1000.0, Single(Solid.Subtract(cube, box), "cube - box").Volume(1e-4), 36 * depth + 1e-6, "cube - box");
            Assert.AreEqual(180.0, Single(Solid.Subtract(box, cube), "box - cube").Volume(1e-4), 36 * depth + 1e-6, "box - cube");
        }

        /// <summary>
        /// A box 1e-5 above the top face of a cube, within the precision of the operation (1.7e-5). The faces were taken as
        /// overlapping, but the vertical edges of the box, which end 1e-5 above the face, did not intersect it: the tolerance of
        /// their parameter was fixed at 1e-6, i.e. 5e-6 for an edge of 5. Without the intersection points the top face of the
        /// cube was not split, cube - box gave the reversed box, a negative volume, and the union was null (issue #400).
        /// </summary>
        [TestMethod]
        public void a_box_at_the_precision_above_a_face_touches_it()
        {
            Solid cube = Box(0, 0, 0, 10, 10, 10);
            Solid box = Box(2, 2, 10 + 1e-5, 6, 6, 5);
            Assert.AreEqual(1000.0, Single(Solid.Subtract(cube, box), "cube - box").Volume(1e-4), 1e-3, "cube - box");
            Assert.AreEqual(180.0, Single(Solid.Subtract(box, cube), "box - cube").Volume(1e-4), 1e-3, "box - cube");
            Solid union = Solid.Unite(cube, box);
            Assert.IsNotNull(union, "cube + box");
            Assert.AreEqual(1180.0, Single(new[] { union }, "cube + box").Volume(1e-4), 1e-3, "cube + box");
        }

        /// <summary>
        /// A blind hole whose top is 1e-5 below the top face of the box, within the precision of the operation (1.4e-5): the
        /// difference was the unchanged box and the union the cylinder alone, for the same reason as in
        /// <see cref="a_box_at_the_precision_above_a_face_touches_it"/>.
        /// </summary>
        [TestMethod]
        public void a_blind_hole_ending_at_the_precision_below_a_face()
        {
            Solid cube = Box(0, 0, 0, 10, 10, 10);
            Solid cylinder = Make3D.MakeCylinder(new GeoPoint(5, 5, 4), 2 * GeoVector.XAxis, (6 - 1e-5) * GeoVector.ZAxis);
            double hole = 4 * Math.PI * 6;
            Assert.AreEqual(1000.0 - hole, VolumeOf(Solid.Subtract(cube, cylinder), "cube - cylinder"), 1e-3, "cube - cylinder");
            Solid union = Solid.Unite(cube, cylinder);
            Assert.IsNotNull(union, "cube + cylinder");
            Assert.AreEqual(1000.0, Single(new[] { union }, "cube + cylinder").Volume(1e-4), 1e-3, "cube + cylinder");
        }

        /// <summary>
        /// Two cylinders of radius 5 and 5 + <paramref name="dr"/> on the same axis, the longer one around the shorter one (or inside
        /// it): within the precision of the operation (3e-5 here) the mantles coincide. CylindricalSurface.SameGeometry compared the
        /// radii with Precision.eps instead of the precision passed in, so for 1e-6 and 1e-5 the mantles were neither overlapping nor
        /// intersecting, and the intersection was empty (issue #400).
        /// </summary>
        [DataTestMethod]
        [DataRow(1e-6)]
        [DataRow(-1e-6)]
        [DataRow(1e-5)]
        [DataRow(-1e-5)]
        public void coaxial_cylinders_whose_radii_differ_by_less_than_the_precision(double dr)
        {
            Solid shorter = Make3D.MakeCylinder(GeoPoint.Origin, 5 * GeoVector.XAxis, 10 * GeoVector.ZAxis);
            Solid longer = Make3D.MakeCylinder(new GeoPoint(0, 0, -5), (5 + dr) * GeoVector.XAxis, 20 * GeoVector.ZAxis);
            double common = 10 * Math.PI * Math.Pow(Math.Min(5, 5 + dr), 2);
            double tolerance = 1e-3 + 2 * Math.PI * 5 * 20 * Math.Abs(dr); // the mantle dr thick
            Assert.AreEqual(common, Single(Solid.Intersect(shorter, longer), "shorter * longer").Volume(1e-4), tolerance, "shorter * longer");
            Assert.AreEqual(longer.Volume(1e-4) - common, VolumeOf(Solid.Subtract(longer, shorter), "longer - shorter"), tolerance, "longer - shorter");
        }

        /// <summary>
        /// Two cylinders crossing at right angles with axes that meet, A with radius 5 along z, B with radius 5 + <paramref name="d"/>
        /// along x, both 20 long. Within the precision of the operation (2.5e-5 here) the radii are the same, and the cylinders intersect
        /// in four half ellipses, which meet where the cylinders touch. The exact intersection curves turn too sharply there to be
        /// followed, and the edges of B at these points only touch A within the precision, so no vertex was made there: the results were
        /// empty, a whole cylinder or wrong (issue #458).
        /// </summary>
        [DataTestMethod]
        [DataRow(1e-7)]
        [DataRow(-1e-7)]
        [DataRow(3e-7)]
        [DataRow(-3e-7)]
        [DataRow(1e-6)]
        [DataRow(-1e-6)]
        [DataRow(1e-5)]
        [DataRow(-1e-5)]
        public void crossing_cylinders_whose_radii_differ_by_less_than_the_precision(double d)
        {
            Solid A() => Make3D.MakeCylinder(new GeoPoint(0, 0, -10), 5 * GeoVector.XAxis, 20 * GeoVector.ZAxis);
            Solid B() => Make3D.MakeCylinder(new GeoPoint(-10, 0, 0), (5 + d) * GeoVector.YAxis, 20 * GeoVector.XAxis);
            double va = 500 * Math.PI, vb = 20 * Math.PI * (5 + d) * (5 + d);
            double common = IntersectionCurveVolumeTests.Common(5, 5 + d);
            double tolerance = 1e-3 + 2 * Math.PI * 5 * 20 * Math.Abs(d); // a mantle d thick
            Assert.AreEqual(common, VolumeOf(Solid.Intersect(A(), B()), "a * b"), tolerance, "a * b");
            Assert.AreEqual(va - common, VolumeOf(Solid.Subtract(A(), B()), "a - b"), tolerance, "a - b");
            Assert.AreEqual(vb - common, VolumeOf(Solid.Subtract(B(), A()), "b - a"), tolerance, "b - a");
            Solid union = Solid.Unite(A(), B());
            Assert.IsNotNull(union, "a + b");
            Assert.AreEqual(va + vb - common, union.Volume(1e-4), tolerance, "a + b");
        }

        [TestMethod]
        public void cylinders_are_the_same_geometry_within_the_precision()
        {
            CylindricalSurface a = new CylindricalSurface(GeoPoint.Origin, 5 * GeoVector.XAxis, 5 * GeoVector.YAxis, GeoVector.ZAxis);
            CylindricalSurface b = new CylindricalSurface(new GeoPoint(1e-6, 0, 0), (5 + 1e-6) * GeoVector.XAxis, (5 + 1e-6) * GeoVector.YAxis, GeoVector.ZAxis);
            BoundingRect bounds = new BoundingRect(0, 0, Math.PI, 10);
            Assert.IsTrue(a.SameGeometry(bounds, b, bounds, 1e-5, out _), "within 1e-5");
            Assert.IsFalse(a.SameGeometry(bounds, b, bounds, 1e-7, out _), "not within 1e-7");
        }

        /// <summary>
        /// Two spheres of radius 5 and 5 + <paramref name="dr"/> with the same centre: within the precision of the operation (2e-5
        /// here) they are the same sphere, and each half of one overlaps the same half of the other. All four operations threw a
        /// NullReferenceException, also for two identical spheres: the outline of the common part of two overlapping faces was
        /// collected from the 3d curves of their edges, and the edge at a pole of a sphere has none. With the pole edges added, a
        /// half sphere also had a "common part" with the opposite half of the other sphere, with which it shares only the seams,
        /// and all four halves have the same two vertices (the poles), so the duplicates were not recognized.
        /// </summary>
        [TestMethod]
        [DataRow(0.0)]
        [DataRow(1e-7)]
        [DataRow(-1e-7)]
        [DataRow(1e-6)]
        [DataRow(-1e-6)]
        [DataRow(1e-5)]
        [DataRow(-1e-5)]
        public void concentric_spheres_whose_radii_differ_by_less_than_the_precision(double dr)
        {
            Solid A() => Make3D.MakeSphere(GeoPoint.Origin, 5);
            Solid B() => Make3D.MakeSphere(GeoPoint.Origin, 5 + dr);
            double va = 4.0 / 3.0 * Math.PI * 125, vb = 4.0 / 3.0 * Math.PI * Math.Pow(5 + dr, 3);
            double common = Math.Min(va, vb);
            double tolerance = 1e-3 + 4 * Math.PI * 25 * Math.Abs(dr); // a layer dr thick
            // the edges at the poles of a sphere are open edges, so not Single and VolumeOf here
            double Volume(Solid[] result, string what)
            {
                Assert.IsNotNull(result, what);
                foreach (Solid solid in result) Assert.AreEqual(0, solid.Shells[0].OpenEdgesExceptPoles.Length, what + ": open edges");
                return result.Sum(s => s.Volume(1e-4));
            }
            Solid[] intersection = Solid.Intersect(A(), B());
            Assert.AreEqual(common, Volume(intersection, "a * b"), tolerance, "a * b");
            Assert.AreEqual(1, intersection.Length, "a * b: number of solids");
            Assert.AreEqual(2, intersection[0].Shells[0].Faces.Length, "a * b: the two halves of a sphere");
            Solid union = Solid.Unite(A(), B());
            Assert.IsNotNull(union, "a + b");
            Assert.AreEqual(Math.Max(va, vb), Volume(new[] { union }, "a + b"), tolerance, "a + b");
            Assert.AreEqual(va - common, Volume(Solid.Subtract(A(), B()), "a - b"), tolerance, "a - b");
            Assert.AreEqual(vb - common, Volume(Solid.Subtract(B(), A()), "b - a"), tolerance, "b - a");
        }

        /// <summary>
        /// A sphere is the same geometry as itself with the orientation reversed, turned about its axis or turned upside down,
        /// and <c>firstToSecond</c> must map the parameters of a point to the parameters of the same point on the other one.
        /// For a sphere with parallel axes it was the identity, whatever the directions of the axes were:
        /// <see cref="Precision.SameDirection(GeoVector, GeoVector, bool)"/> is also true for opposite vectors, and
        /// <see cref="SphericalSurface.ReverseOrientation"/> reverses the y-axis. The boolean operations take the orientation
        /// of two coincident faces from the determinant, so a - b of two spheres with the same axes saw the faces of a and the
        /// reversed faces of b as faces with the same orientation.
        /// </summary>
        [TestMethod]
        [DataRow(false, 0.0, false, DisplayName = "the same sphere")]
        [DataRow(true, 0.0, false, DisplayName = "reversed")]
        [DataRow(false, 90.0, false, DisplayName = "turned about the axis by 90°")]
        [DataRow(true, 180.0, false, DisplayName = "turned about the axis by 180° and reversed")]
        [DataRow(false, 0.0, true, DisplayName = "upside down")]
        [DataRow(true, 70.0, true, DisplayName = "upside down, turned by 70° and reversed")]
        public void firstToSecond_of_spheres_with_parallel_axes_maps_to_the_same_points(bool reversed, double degrees, bool upsideDown)
        {
            SphericalSurface a = new SphericalSurface(new GeoPoint(1, 2, 3), 5 * GeoVector.XAxis, 5 * GeoVector.YAxis, 5 * GeoVector.ZAxis);
            SphericalSurface b = (SphericalSurface)a.Clone();
            if (degrees != 0.0) b.Modify(ModOp.Rotate(a.Location, GeoVector.ZAxis, SweepAngle.Deg(degrees)));
            if (upsideDown) b.Modify(ModOp.Rotate(a.Location, GeoVector.XAxis, SweepAngle.Deg(180)));
            if (reversed) b.ReverseOrientation();
            BoundingRect bounds = new BoundingRect(0, -Math.PI / 2, Math.PI, Math.PI / 2);
            Assert.IsTrue(a.SameGeometry(bounds, b, bounds, 1e-5, out ModOp2D firstToSecond));
            Assert.IsFalse(firstToSecond.IsNull, "the poles are the same, so there is a linear mapping");
            foreach (GeoPoint2D uv in new[] { new GeoPoint2D(0.3, 0.2), new GeoPoint2D(2.0, -1.0), new GeoPoint2D(3.0, 1.2) })
            {
                Assert.IsTrue((a.PointAt(uv) | b.PointAt(firstToSecond * uv)) < 1e-9, $"the point at {uv} is {a.PointAt(uv) | b.PointAt(firstToSecond * uv)} away");
            }
            GeoPoint2D at = new GeoPoint2D(1.0, 0.5);
            bool sameNormal = a.GetNormal(at) * b.GetNormal(firstToSecond * at) > 0;
            Assert.AreEqual(sameNormal, firstToSecond.Determinant > 0, "the sign of the determinant tells whether the normals agree");
        }

        /// <summary>
        /// Two spheres of radius 5 and 5 + <paramref name="dr"/> with the same centre and the same axes are the same sphere for
        /// an operation with a precision of 2e-5: the differences are empty, union and intersection are one sphere, for every
        /// <paramref name="dr"/> below the precision including 0. The differences were a closed shell without volume instead,
        /// made of one half of a and the same half of b reversed: with the wrong <c>firstToSecond</c> (see
        /// <see cref="firstToSecond_of_spheres_with_parallel_axes_maps_to_the_same_points"/>) the halves of a and the reversed
        /// halves of b counted as overlapping faces with the same orientation. Whether such a shell was returned or dropped
        /// depended on the sign of the volume of its mesh, which is noise for <paramref name="dr"/> == 0. With
        /// <paramref name="degrees"/> the second sphere is turned about the common axis, which leaves the axes parallel.
        /// <para>
        /// <paramref name="tilted"/>: the second sphere is turned about another axis, so each half of one sphere overlaps both
        /// halves of the other, and the seams cross. With radii 1e-6 to 5e-6 apart the intersection was empty and the union
        /// consisted of both spheres (twice the volume): the crossing points of the seams were looked for with
        /// <see cref="Precision.eps"/> (1e-6) instead of the precision of the operation, so the halves were not split. With radii
        /// 1e-5 and more apart, the ray test for parts without intersection found the smaller sphere inside the bigger one, which
        /// gave the right volume by accident, and with the halves split gave the smaller sphere twice.
        /// </para>
        /// </summary>
        [TestMethod]
        [DataRow(0.0, 0.0, false)]
        [DataRow(1e-7, 0.0, false)]
        [DataRow(-1e-7, 0.0, false)]
        [DataRow(3e-7, 0.0, false)]
        [DataRow(-3e-7, 0.0, false)]
        [DataRow(1e-6, 0.0, false)]
        [DataRow(-1e-6, 0.0, false)]
        [DataRow(1e-5, 0.0, false)]
        [DataRow(-1e-5, 0.0, false)]
        [DataRow(0.0, 180.0, false)]
        [DataRow(1e-6, 180.0, false)]
        [DataRow(-1e-6, 180.0, false)]
        [DataRow(0.0, 17.0, true)]
        [DataRow(1e-7, 17.0, true)]
        [DataRow(1e-6, 17.0, true)]
        [DataRow(-2e-6, 17.0, true)]
        [DataRow(5e-6, 17.0, true)]
        [DataRow(1e-5, 17.0, true)]
        [DataRow(-1e-5, 17.0, true)]
        [DataRow(2e-5, 17.0, true)]
        public void concentric_spheres_within_the_precision_are_one_sphere(double dr, double degrees, bool tilted)
        {
            Solid A() => Make3D.MakeSphere(GeoPoint.Origin, 5);
            Solid B()
            {
                Solid b = Make3D.MakeSphere(GeoPoint.Origin, 5 + dr);
                if (degrees != 0.0) b.Modify(ModOp.Rotate(GeoPoint.Origin, tilted ? new GeoVector(1, 2, 3) : GeoVector.ZAxis, SweepAngle.Deg(degrees)));
                return b;
            }
            Solid[] aMinusB = Solid.Subtract(A(), B());
            Assert.AreEqual(0, aMinusB?.Length ?? 0, "a - b: the spheres coincide, nothing is left");
            Solid[] bMinusA = Solid.Subtract(B(), A());
            Assert.AreEqual(0, bMinusA?.Length ?? 0, "b - a: the spheres coincide, nothing is left");
            void IsOneSphere(Solid[] result, double radius, string what)
            {
                Assert.IsNotNull(result, what);
                Assert.AreEqual(1, result.Length, what + ": number of solids");
                Assert.AreEqual(1, result[0].Shells.Length, what + ": number of shells");
                Shell shell = result[0].Shells[0];
                Assert.AreEqual(0, shell.OpenEdgesExceptPoles.Length, what + ": open edges");
                foreach (Face face in shell.Faces)
                {
                    Assert.IsInstanceOfType(face.Surface, typeof(SphericalSurface), what);
                    Assert.AreEqual(radius, ((SphericalSurface)face.Surface).RadiusX, 1e-11, what + ": all faces on the same sphere");
                    GeoPoint2D uv = face.Area.GetSomeInnerPoint();
                    Assert.IsTrue(face.Surface.GetNormal(uv) * (face.Surface.PointAt(uv) - GeoPoint.Origin) > 0, what + ": the normals point outwards");
                }
                double volume = 4.0 / 3.0 * Math.PI * Math.Pow(radius, 3);
                Assert.AreEqual(volume, ShellMetrics.IntegratedVolume(shell), volume * 1e-6, what + ": volume");
            }
            // the common face lies on the surface behind the other one: the smaller sphere for the intersection, the bigger for the union
            IsOneSphere(Solid.Intersect(A(), B()), 5 + Math.Min(dr, 0.0), "a * b");
            Solid union = Solid.Unite(A(), B());
            IsOneSphere(union == null ? null : new[] { union }, 5 + Math.Max(dr, 0.0), "a + b");
        }

        /// <summary>
        /// A cylinder of radius 5 + <paramref name="d"/> standing in the middle of a cube of 10 and reaching through its top and
        /// bottom: it reaches through the four sides by d, in strips sqrt(2 * 5 * d) wide on both sides of the lines where a
        /// cylinder of radius 5 touches them. At d == 1e-5 (the precision is 2.6e-5) the strips are 2e-2 wide and a real
        /// intersection, at an angle of 2e-3. Two things failed: the orientation of the two lines in a side was probed 2e-1
        /// beside each line, beyond the other line, where cylinder and side lie as if they only touched, so the lines were
        /// dropped; and the circles in the planes of top and bottom, which leave these faces by d between the two lines, were
        /// kept as edges there. The intersection was empty, cylinder - cube the whole cylinder, and there was no union.
        /// </summary>
        [TestMethod]
        [DataRow(1e-5)]
        [DataRow(2e-5)]
        [DataRow(1e-4)]
        public void a_cylinder_reaching_through_the_sides_of_a_cube_by_the_precision(double d)
        {
            Solid Cube() => Box(0, 0, 0, 10, 10, 10);
            Solid Cylinder() => Make3D.MakeCylinder(new GeoPoint(5, 5, -5), (5 + d) * GeoVector.XAxis, 20 * GeoVector.ZAxis);
            double r = 5 + d;
            double segment = r * r * Math.Acos((r - d) / r) - (r - d) * Math.Sqrt(2 * r * d - d * d); // of the circle outside one side
            double vc = 20 * Math.PI * r * r, common = 10 * (Math.PI * r * r - 4 * segment);
            const double tolerance = 1e-3;
            Assert.AreEqual(common, Single(Solid.Intersect(Cube(), Cylinder()), "cube * cylinder").Volume(1e-4), tolerance, "cube * cylinder");
            Solid[] corners = Solid.Subtract(Cube(), Cylinder());
            Assert.AreEqual(1000 - common, VolumeOf(corners, "cube - cylinder"), tolerance, "cube - cylinder");
            Assert.AreEqual(4, corners.Length, "cube - cylinder: the four corners");
            Assert.AreEqual(vc - common, VolumeOf(Solid.Subtract(Cylinder(), Cube()), "cylinder - cube"), tolerance, "cylinder - cube");
            Solid union = Solid.Unite(Cube(), Cylinder());
            Assert.IsNotNull(union, "cube + cylinder");
            Assert.AreEqual(1000 + vc - common, Single(new[] { union }, "cube + cylinder").Volume(1e-4), tolerance, "cube + cylinder");
        }

        /// <summary>
        /// A torus around a cylinder on its axis, the cylinder thinner than the hole: they do not touch. The seam of the cylinder
        /// lies in the plane in which the two faces of the torus meet, so the normal in the middle of each face of the torus, which
        /// decides whether the torus is inside the cylinder, passes through the axis and hits the seam and the edge opposite of it.
        /// Undecided was taken as "not inside": torus - cylinder was empty and the union was the cylinder alone.
        /// </summary>
        [TestMethod]
        [DataRow(1.5)]
        [DataRow(1.9975)]
        [DataRow(1.999999)]
        public void a_torus_around_a_cylinder_on_its_axis(double radius)
        {
            Solid Torus() => Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 3, 1);
            Solid Cylinder() => Make3D.MakeCylinder(new GeoPoint(0, 0, -5), radius * GeoVector.XAxis, 10 * GeoVector.ZAxis);
            double vt = 6 * Math.PI * Math.PI, vc = 10 * Math.PI * radius * radius;
            Assert.AreEqual(vt, Single(Solid.Subtract(Torus(), Cylinder()), "torus - cylinder").Volume(1e-4), 1e-2, "torus - cylinder");
            Assert.AreEqual(vc, Single(Solid.Subtract(Cylinder(), Torus()), "cylinder - torus").Volume(1e-4), 1e-2, "cylinder - torus");
            Assert.AreEqual(0.0, VolumeOf(Solid.Intersect(Torus(), Cylinder()), "torus * cylinder"), 1e-6, "torus * cylinder");
            Assert.IsNull(Solid.Unite(Torus(), Cylinder()), "torus + cylinder: they do not touch");
        }

        /// <summary>
        /// A cylinder of radius 5 standing on a cube of 10 and reaching <paramref name="depth"/> into it: its bottom circle touches
        /// the four top edges of the cube from inside. The vertices at these points are merged with the precision of the operation
        /// and then lie up to <paramref name="depth"/> above the circle, but whether a vertex splits a known intersection curve was
        /// asked with 1e-6. The circle was not split and came a second time as the intersection of the surfaces: no union.
        /// </summary>
        [TestMethod]
        [DataRow(1e-5)]
        [DataRow(5e-6)]
        public void a_cylinder_standing_flush_with_the_edges_of_a_cube_and_reaching_into_it_by_less_than_the_precision(double depth)
        {
            Solid Cube() => Box(0, 0, 0, 10, 10, 10);
            Solid Cylinder() => Make3D.MakeCylinder(new GeoPoint(5, 5, 10 - depth), 5 * new GeoVector(Math.Cos(0.5), Math.Sin(0.5), 0), 10 * GeoVector.ZAxis);
            double common = 25 * Math.PI * depth;
            const double tolerance = 2e-3;
            Solid union = Solid.Unite(Cube(), Cylinder());
            Assert.IsNotNull(union, "cube + cylinder");
            Assert.AreEqual(1000 + 250 * Math.PI - common, Single(new[] { union }, "cube + cylinder").Volume(1e-4), tolerance, "cube + cylinder");
            Assert.AreEqual(1000 - common, VolumeOf(Solid.Subtract(Cube(), Cylinder()), "cube - cylinder"), tolerance, "cube - cylinder");
            Assert.AreEqual(250 * Math.PI - common, VolumeOf(Solid.Subtract(Cylinder(), Cube()), "cylinder - cube"), tolerance, "cylinder - cube");
            Assert.AreEqual(common, VolumeOf(Solid.Intersect(Cube(), Cylinder()), "cube * cylinder"), tolerance, "cube * cylinder");
        }

        /// <summary>
        /// Two cylinders side by side, the thinner one reaching 1e-5 into the other and beyond its top. In thinner - thicker the
        /// strip of the thicker cylinder inside the thinner one ends at the top in an arc of the thinner cylinder: the lens between
        /// the two circles is 2.5e-6 wide and vanishes. That arc lies on the thicker cylinder within the precision, but it is curved
        /// the other way round, and its 2d curve on the cylinder went the long way round the cylinder: the face was triangulated
        /// over the whole period and the volume of the result was wrong by 0.2.
        /// </summary>
        [TestMethod]
        [DataRow(1e-5)]
        public void the_arc_of_a_cylinder_touching_another_one_from_outside(double depth)
        {
            Solid Thick() => Make3D.MakeCylinder(GeoPoint.Origin, 5 * GeoVector.XAxis, 10 * GeoVector.ZAxis);
            Solid Thin() => Make3D.MakeCylinder(new GeoPoint(8 - depth, 0, 2), 3 * GeoVector.YAxis, 10 * GeoVector.ZAxis);
            Solid rest = Single(Solid.Subtract(Thin(), Thick()), "thin - thick");
            Assert.AreEqual(90 * Math.PI, rest.Volume(1e-4), 1e-2, "thin - thick");
        }

        /// <summary>
        /// A cylinder of radius 3 lying half in a cube, its axis <paramref name="above"/> the top face: the plane of that face cuts
        /// the cylinder in two lines which run along its seams at that distance, outside of one half of the cylinder by less than
        /// the precision. They are intersection edges all the same (unlike the arcs in
        /// <see cref="a_cylinder_reaching_through_the_sides_of_a_cube_by_the_precision"/>, which leave the face between two points
        /// on its border).
        /// </summary>
        [TestMethod]
        [DataRow(1e-5)]
        [DataRow(-1e-5)]
        [DataRow(1e-6)]
        public void a_cylinder_whose_axis_lies_in_a_face_of_a_cube_within_the_precision(double above)
        {
            Solid Cube() => Box(0, 0, 0, 10, 10, 10);
            Solid Cylinder() => Make3D.MakeCylinder(new GeoPoint(-5, 5, 10 + above), 3 * GeoVector.YAxis, 20 * GeoVector.XAxis);
            double common = 10 * (4.5 * Math.PI - 6 * above); // half of the circle, and a strip 6 wide
            const double tolerance = 2e-3;
            Assert.AreEqual(common, Single(Solid.Intersect(Cube(), Cylinder()), "cube * cylinder").Volume(1e-4), tolerance, "cube * cylinder");
            Assert.AreEqual(1000 - common, Single(Solid.Subtract(Cube(), Cylinder()), "cube - cylinder").Volume(1e-4), tolerance, "cube - cylinder");
            Assert.AreEqual(180 * Math.PI - common, VolumeOf(Solid.Subtract(Cylinder(), Cube()), "cylinder - cube"), tolerance, "cylinder - cube");
        }

        /// <summary>
        /// A pin of radius 2 + <paramref name="d"/> through a hole of radius 2 in a cube of 10 (issue #688). The precision of the
        /// operation is 3.6e-5 here, so within it the pin fits the hole: the intersection is a ring <paramref name="d"/> thick or
        /// nothing. The edges which the top and bottom of the plate cut on the pin and those which the wall of the hole leaves on
        /// it cancel each other, and the pin was left whole. Whether it belonged to the intersection was then decided by a ray from
        /// its side face, which starts <paramref name="d"/> outside the wall: for <paramref name="d"/> above 1e-5 the intersection
        /// was the whole pin, 201 instead of 0.003.
        /// </summary>
        [TestMethod]
        [DataRow(1e-5)]
        [DataRow(1.01e-5)]
        [DataRow(2e-5)]
        [DataRow(3.5e-5)]
        [DataRow(5e-5)]
        [DataRow(-2e-5)]
        public void a_pin_thicker_than_its_hole_by_less_than_the_precision(double d)
        {
            Solid Plate() => Solid.Subtract(Box(0, 0, 0, 10, 10, 10), Make3D.MakeCylinder(new GeoPoint(5, 5, -1), 2 * GeoVector.XAxis, 12 * GeoVector.ZAxis))[0];
            Solid Pin() => Make3D.MakeCylinder(new GeoPoint(5, 5, -3), (2 + d) * GeoVector.XAxis, 16 * GeoVector.ZAxis);
            double ring = 10 * Math.PI * Math.Max(0, (2 + d) * (2 + d) - 4);
            double plate = 1000 - 40 * Math.PI, pin = 16 * Math.PI * (2 + d) * (2 + d);
            double tolerance = 1e-3 + 2 * Math.PI * 2 * 16 * Math.Abs(d); // a mantle d thick
            Assert.AreEqual(ring, VolumeOf(Solid.Intersect(Plate(), Pin()), "plate * pin"), tolerance, "plate * pin");
            Assert.AreEqual(plate - ring, VolumeOf(Solid.Subtract(Plate(), Pin()), "plate - pin"), tolerance, "plate - pin");
            Assert.AreEqual(pin - ring, VolumeOf(Solid.Subtract(Pin(), Plate()), "pin - plate"), tolerance, "pin - plate");
            Solid union = Solid.Unite(Plate(), Pin());
            Assert.IsNotNull(union, "plate + pin");
            Assert.AreEqual(plate + pin - ring, union.Volume(1e-4), tolerance, "plate + pin");
        }

        /// <summary>
        /// A ring (a torus with a tube of radius 1 + <paramref name="d"/>) in a groove of radius 1, half of it in the top of a plate,
        /// optionally upside down (issue #688). The precision of the operation is 2.8e-5 here, so the tube and the groove are different
        /// surfaces, and the equator of the ring cuts the top of the plate in circles <paramref name="d"/> beside the edges of the
        /// groove. An edge counted as on the outline of a face up to 10 times the precision away, so these circles were taken as the
        /// edges of the groove: ring - plate was empty and upside down there was no union. With an edge taken as on the outline only
        /// where it also lies on the surface on the other side of the outline (the groove), within the precision, the circles cut a
        /// narrow ring off the top of the plate; and for a gap the circles lie in the opening of the groove and do not cut the plate.
        /// </summary>
        [TestMethod]
        [DataRow(3e-5, false)]
        [DataRow(1e-4, false)]
        [DataRow(-3e-5, false)]
        [DataRow(-1e-4, false)]
        [DataRow(3e-5, true)]
        [DataRow(1e-4, true)]
        [DataRow(-3e-5, true)]
        [DataRow(-1e-4, true)]
        public void a_ring_in_a_groove_with_a_tube_thicker_or_thinner_than_the_groove(double d, bool upsideDown)
        {
            Solid Plate() => Solid.Subtract(Box(-6, -6, -3, 12, 12, 3), Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 3, 1))[0];
            Solid Ring()
            {
                Solid ring = Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 3, 1 + d);
                if (upsideDown) ring.Modify(ModOp.Rotate(GeoPoint.Origin, GeoVector.XAxis, SweepAngle.Deg(180)));
                ring.Modify(ModOp.Rotate(GeoPoint.Origin, GeoVector.ZAxis, SweepAngle.Deg(17))); // the seams in different places
                return ring;
            }
            double plate = 432 - 3 * Math.PI * Math.PI, ring = 6 * Math.PI * Math.PI * (1 + d) * (1 + d);
            double common = 3 * Math.PI * Math.PI * (Math.Pow(1 + Math.Max(0, d), 2) - 1);
            double tolerance = 1e-3 + 60 * Math.Abs(d); // the half of the tube d thick
            Assert.AreEqual(common, VolumeOf(Solid.Intersect(Plate(), Ring()), "plate * ring"), tolerance, "plate * ring");
            Assert.AreEqual(plate - common, VolumeOf(Solid.Subtract(Plate(), Ring()), "plate - ring"), tolerance, "plate - ring");
            Assert.AreEqual(ring - common, VolumeOf(Solid.Subtract(Ring(), Plate()), "ring - plate"), tolerance, "ring - plate");
            Solid union = Solid.Unite(Plate(), Ring());
            if (d > 0)
            {
                Assert.IsNotNull(union, "plate + ring");
                Assert.AreEqual(plate + ring - common, union.Volume(1e-4), tolerance, "plate + ring");
            }
            // with a gap the two solids are disjoint, and Solid.Unite returns null
            else Assert.IsNull(union, "plate + ring");
        }

        /// <summary>
        /// A pin of radius 2 - 3e-5 in the middle of a hole of radius 2 through a cube of 10, shorter than the hole (issue #688). The gap
        /// is the precision of the operation within rounding (3e-5): the mantles are not the same surface, but the circle in which the
        /// top of the pin cuts the wall of the hole, 3e-5 beside the edge of the top, was taken as on it, the wall was cut along these
        /// circles, and the intersection was the pin, plate - pin empty. The circle is not on the edge any more: it is not on the mantle
        /// of the pin within the precision.
        /// </summary>
        [TestMethod]
        public void a_short_pin_in_a_hole_with_a_gap_of_the_precision()
        {
            const double d = -3e-5;
            Solid Plate() => Solid.Subtract(Box(0, 0, 0, 10, 10, 10), Make3D.MakeCylinder(new GeoPoint(5, 5, -1), 2 * GeoVector.XAxis, 12 * GeoVector.ZAxis))[0];
            Solid Pin() => Make3D.MakeCylinder(new GeoPoint(5, 5, 2), (2 + d) * new GeoVector(Math.Cos(17 * Math.PI / 180), Math.Sin(17 * Math.PI / 180), 0), 6 * GeoVector.ZAxis);
            double plate = 1000 - 40 * Math.PI, pin = 6 * Math.PI * (2 + d) * (2 + d);
            const double tolerance = 1e-3;
            Assert.AreEqual(0.0, VolumeOf(Solid.Intersect(Plate(), Pin()), "plate * pin"), tolerance, "plate * pin");
            Assert.AreEqual(plate, VolumeOf(Solid.Subtract(Plate(), Pin()), "plate - pin"), tolerance, "plate - pin");
            Assert.AreEqual(pin, VolumeOf(Solid.Subtract(Pin(), Plate()), "pin - plate"), tolerance, "pin - plate");
        }

        private static GeoVector SeamAt(double degrees) => new GeoVector(Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180), 0);
        private static double Frustum(double r0, double r1, double h) => Math.PI * h / 3 * (r0 * r0 + r0 * r1 + r1 * r1);

        /// <summary>
        /// Two frustums on the same cone (radius 5 at the bottom, 2 at the top, height 10), the second one <paramref name="d"/> wider,
        /// with its seam turned by 17 degrees and optionally upside down (issue #688). The precision of the operation is 3e-5 here. For
        /// d == -3e-5 the cones are the same surface (their normal distance is 2.9e-5), but the vertices on the seam of the first cone are
        /// a little more than 3e-5 away from the circles at the ends of the second one. The circles were split at these vertices all the
        /// same, the intersection edges along them were not, and they did not match any more: the intersection was empty and there was no
        /// union. An edge is now only split at a vertex within the precision, like the intersection edges.
        /// </summary>
        [TestMethod]
        [DataRow(-3e-5, false)]
        [DataRow(-3e-5, true)]
        [DataRow(3e-5, false)]
        [DataRow(3e-5, true)]
        public void two_frustums_on_the_same_cone_the_precision_apart(double d, bool upsideDown)
        {
            Solid A() => Make3D.MakeCone(GeoPoint.Origin, GeoVector.XAxis, 10 * GeoVector.ZAxis, 5, 2);
            Solid B() => upsideDown ? Make3D.MakeCone(new GeoPoint(0, 0, 10), SeamAt(17), -10 * GeoVector.ZAxis, 2 + d, 5 + d)
                : Make3D.MakeCone(GeoPoint.Origin, SeamAt(17), 10 * GeoVector.ZAxis, 5 + d, 2 + d);
            double a = Frustum(5, 2, 10), b = Frustum(5 + d, 2 + d, 10), common = Frustum(5 + Math.Min(0, d), 2 + Math.Min(0, d), 10);
            double tolerance = 1e-3 + 230 * Math.Abs(d); // a mantle d thick
            Assert.AreEqual(common, VolumeOf(Solid.Intersect(A(), B()), "A * B"), tolerance, "A * B");
            Assert.AreEqual(a - common, VolumeOf(Solid.Subtract(A(), B()), "A - B"), tolerance, "A - B");
            Assert.AreEqual(b - common, VolumeOf(Solid.Subtract(B(), A()), "B - A"), tolerance, "B - A");
            Solid union = Solid.Unite(A(), B());
            Assert.IsNotNull(union, "A + B");
            Assert.AreEqual(a + b - common, union.Volume(1e-4), tolerance, "A + B");
        }

        /// <summary>
        /// A conical plug (radius 4.4 + <paramref name="d"/> at z == 2, 2.6 + <paramref name="d"/> at z == 8, seam turned by 17
        /// degrees, optionally upside down) in a conical hole through a plate 10 thick (radius 5 at the bottom, 2 at the top), issue
        /// #688. The precision of the operation is 5e-5 here, and the cone of the plug is 0.958 <paramref name="d"/> away from the cone
        /// of the hole. From d == 5e-5 to 5.2e-5 the cones are the same surface, but the circles at the ends of the plug are further than
        /// the precision from the circles where the top and bottom of the plug cut the wall of the hole, deviation / sin(angle of the
        /// surfaces). The two circles were split at different vertices, and there was no union. A vertex within the precision of two
        /// surfaces is now taken as on their intersection curve up to that distance.
        /// </summary>
        [TestMethod]
        [DataRow(4.9e-5, false)]
        [DataRow(5e-5, false)]
        [DataRow(5.1e-5, false)]
        [DataRow(6e-5, false)]
        [DataRow(5e-5, true)]
        [DataRow(5.1e-5, true)]
        public void a_short_conical_plug_thicker_than_its_hole_by_the_precision(double d, bool upsideDown)
        {
            Solid Plate() => Solid.Subtract(Box(-10, -10, 0, 20, 20, 10), Make3D.MakeCone(new GeoPoint(0, 0, -5), GeoVector.XAxis, 20 * GeoVector.ZAxis, 6.5, 0.5))[0];
            Solid Plug() => upsideDown ? Make3D.MakeCone(new GeoPoint(0, 0, 8), SeamAt(17), -6 * GeoVector.ZAxis, 2.6 + d, 4.4 + d)
                : Make3D.MakeCone(new GeoPoint(0, 0, 2), SeamAt(17), 6 * GeoVector.ZAxis, 4.4 + d, 2.6 + d);
            double plate = 4000 - Frustum(5, 2, 10), plug = Frustum(4.4 + d, 2.6 + d, 6), common = Frustum(4.4 + d, 2.6 + d, 6) - Frustum(4.4, 2.6, 6);
            double tolerance = 1e-3 + 138 * Math.Abs(d); // a mantle d thick
            Assert.AreEqual(common, VolumeOf(Solid.Intersect(Plate(), Plug()), "plate * plug"), tolerance, "plate * plug");
            Assert.AreEqual(plate - common, VolumeOf(Solid.Subtract(Plate(), Plug()), "plate - plug"), tolerance, "plate - plug");
            Assert.AreEqual(plug - common, VolumeOf(Solid.Subtract(Plug(), Plate()), "plug - plate"), tolerance, "plug - plate");
            Solid union = Solid.Unite(Plate(), Plug());
            Assert.IsNotNull(union, "plate + plug");
            Assert.AreEqual(plate + plug - common, union.Volume(1e-4), tolerance, "plate + plug");
        }
    }
}
