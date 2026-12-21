using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// Boolean operations of cylinders, cones and tori whose surfaces coincide within the precision of the operation (they are
    /// |d| apart), with the seams of the two surfaces in different places and the axes also opposite, with the same orientation
    /// (the same solid again) and with opposite normals (a plug in a hole, a ring in a groove). The spheres are in
    /// <see cref="BooleanNearlyCoincidentTests.concentric_spheres_within_the_precision_are_one_sphere"/>; the same pairs run in
    /// the boolean sweep (tests/CADability.BooleanSweep) with more offsets.
    /// </summary>
    [TestClass]
    public class BooleanCoincidentRevolvedTests
    {
        private static Solid Box(double x, double y, double z, double dx, double dy, double dz)
            => Make3D.MakeBox(new GeoPoint(x, y, z), dx * GeoVector.XAxis, dy * GeoVector.YAxis, dz * GeoVector.ZAxis);

        /// <summary>The unit vector in the xy plane at 17° from the x-axis: where the seam of the second solid starts.</summary>
        private static GeoVector Seam => new GeoVector(Math.Cos(17 * Math.PI / 180), Math.Sin(17 * Math.PI / 180), 0);

        private static Solid SeamTurned(Solid solid, bool upsideDown)
        {
            if (upsideDown) solid.Modify(ModOp.Rotate(GeoPoint.Origin, GeoVector.XAxis, SweepAngle.Deg(180)));
            solid.Modify(ModOp.Rotate(GeoPoint.Origin, GeoVector.ZAxis, SweepAngle.Deg(17)));
            return solid;
        }

        private static double Frustum(double r1, double r2, double h) => Math.PI * h / 3 * (r1 * r1 + r1 * r2 + r2 * r2);

        /// <summary>
        /// The greatest distance of a point of the 3d curve of an edge from the surfaces of its faces. Faces on two cones or
        /// two tori which are |d| apart were connected by edges on one of them, or between them: such surfaces do not meet.
        /// </summary>
        private static double OffTheirFaces(Shell shell)
        {
            double res = 0.0;
            foreach (Edge edge in shell.Edges)
            {
                if (edge.Curve3D == null) continue;
                foreach (Face face in new[] { edge.PrimaryFace, edge.SecondaryFace })
                {
                    if (face == null) continue;
                    for (int i = 0; i <= 4; i++)
                    {
                        GeoPoint p = edge.Curve3D.PointAt(i / 4.0);
                        res = Math.Max(res, face.Surface.PointAt(face.Surface.PositionOf(p)) | p);
                    }
                }
            }
            return res;
        }

        /// <summary>
        /// Checks the result of one operation: closed shells with consistent faces and the expected volume. No solid at all is
        /// right where the expected volume is within the tolerance.
        /// </summary>
        private static void AssertVolume(Solid[] result, double expected, double tolerance, string what)
        {
            if (result == null || result.Length == 0)
            {
                Assert.IsTrue(expected <= tolerance, $"{what}: no result, expected a volume of {expected}");
                return;
            }
            foreach (Shell shell in result.SelectMany(s => s.Shells))
            {
                Assert.AreEqual(0, shell.OpenEdgesExceptPoles.Length, what + ": open edges");
                foreach (Face face in shell.Faces) Assert.IsTrue(face.CheckConsistency(), what + ": inconsistent face");
                Assert.AreEqual(0.0, OffTheirFaces(shell), 1e-8, what + ": edges off their faces");
            }
            Assert.AreEqual(expected, result.Sum(s => s.Volume(1e-4)), tolerance, what + ": volume");
        }

        /// <summary>
        /// Checks a - b, b - a, a * b and a + b against the volumes of both solids and of their common part. The faces which
        /// are |d| apart may be taken as coincident, and the result may be bounded by either of them: a layer of
        /// <paramref name="layer"/> (their area times |d|) is accepted.
        /// </summary>
        private static void AssertBooleans(Func<Solid> a, Func<Solid> b, double va, double vb, double common, double layer)
        {
            double tolerance = 1e-6 * Math.Max(va, vb) + layer + 1e-9;
            AssertVolume(Solid.Subtract(a(), b()), va - common, tolerance, "a - b");
            AssertVolume(Solid.Subtract(b(), a()), vb - common, tolerance, "b - a");
            AssertVolume(Solid.Intersect(a(), b()), common, tolerance, "a * b");
            Solid union = Solid.Unite(a(), b());
            AssertVolume(union == null ? null : new[] { union }, va + vb - common, tolerance, "a + b");
        }

        /// <summary>
        /// The mapping from the u/v system of a cylinder, a cone or a torus to that of the same surface turned about its axis,
        /// upside down and reversed maps to the same points, and the sign of its determinant tells whether the normals agree.
        /// <see cref="SphericalSurface.SameGeometry"/> returned the identity for all of these, see
        /// <see cref="BooleanNearlyCoincidentTests.firstToSecond_of_spheres_with_parallel_axes_maps_to_the_same_points"/>; the
        /// three surfaces here calculate the mapping from points and never had that error.
        /// </summary>
        [TestMethod]
        [DataRow("cylinder", false, 0.0, false)]
        [DataRow("cylinder", true, 0.0, false)]
        [DataRow("cylinder", false, 17.0, true)]
        [DataRow("cylinder", true, 17.0, true)]
        [DataRow("cylinder", true, 200.0, false)]
        [DataRow("cone", false, 0.0, false)]
        [DataRow("cone", true, 0.0, false)]
        [DataRow("cone", false, 17.0, true)]
        [DataRow("cone", true, 17.0, true)]
        [DataRow("cone", true, 200.0, false)]
        [DataRow("torus", false, 0.0, false)]
        [DataRow("torus", true, 0.0, false)]
        [DataRow("torus", false, 17.0, true)]
        [DataRow("torus", true, 17.0, true)]
        [DataRow("torus", true, 200.0, false)]
        public void firstToSecond_of_a_turned_and_reversed_surface_maps_to_the_same_points(string kind, bool reversed, double degrees, bool upsideDown)
        {
            GeoPoint location = new GeoPoint(1, 2, 3);
            ISurface a = kind switch
            {
                "cylinder" => new CylindricalSurface(location, 5 * GeoVector.XAxis, 5 * GeoVector.YAxis, GeoVector.ZAxis),
                "cone" => new ConicalSurface(location, GeoVector.XAxis, GeoVector.YAxis, GeoVector.ZAxis, 0.3),
                _ => new ToroidalSurface(location, GeoVector.XAxis, GeoVector.YAxis, GeoVector.ZAxis, 3, 1),
            };
            ISurface b = a.Clone();
            if (degrees != 0.0) b = b.GetModified(ModOp.Rotate(location, GeoVector.ZAxis, SweepAngle.Deg(degrees)));
            if (upsideDown) b = b.GetModified(ModOp.Rotate(location, GeoVector.XAxis, SweepAngle.Deg(180)));
            if (reversed) b.ReverseOrientation();
            BoundingRect bounds = new BoundingRect(0, 1, Math.PI, 3); // v from 1 to 3: one nappe of the cone
            BoundingRect otherBounds = new BoundingRect(b.PositionOf(a.PointAt(bounds.GetCenter())), Math.PI / 2, 1);
            Assert.IsTrue(a.SameGeometry(bounds, b, otherBounds, 1e-5, out ModOp2D firstToSecond));
            Assert.IsFalse(firstToSecond.IsNull, "there is a linear mapping");
            foreach (GeoPoint2D uv in new[] { new GeoPoint2D(0.3, 1.2), new GeoPoint2D(2.0, 2.0), new GeoPoint2D(3.0, 2.9) })
            {
                Assert.IsTrue((a.PointAt(uv) | b.PointAt(firstToSecond * uv)) < 1e-9, $"the point at {uv} is {a.PointAt(uv) | b.PointAt(firstToSecond * uv)} away");
            }
            GeoPoint2D at = new GeoPoint2D(1.0, 1.5);
            bool sameNormal = a.GetNormal(at) * b.GetNormal(firstToSecond * at) > 0;
            Assert.AreEqual(sameNormal, firstToSecond.Determinant > 0, "the sign of the determinant tells whether the normals agree");
        }

        /// <summary>
        /// Two tori on the same centre line, the tube of the second one thicker by <paramref name="d"/> and its seams turned
        /// by 17° about the axis. All four faces of each torus overlap faces of the other one, the equators of both are the
        /// same circles divided in different places, and the circles around the tube of one torus end on the equators of the
        /// other one. Faces with the same surface are not intersected, only their edges with each other, and an edge ending
        /// on another edge was skipped there, as the vertex exists: no edge was split, the intersection was empty and the
        /// union consisted of both tori (twice the volume), for every d below the precision including 0.
        /// </summary>
        [TestMethod]
        [DataRow(0.0, false)]
        [DataRow(0.0, true)]
        [DataRow(1e-7, false)]
        [DataRow(-1e-6, true)]
        [DataRow(1e-5, false)]
        [DataRow(-1e-5, true)]
        public void tori_on_the_same_centre_line_with_turned_seams(double d, bool upsideDown)
        {
            double V(double r) => 6 * Math.PI * Math.PI * r * r;
            AssertBooleans(() => Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 3, 1),
                () => SeamTurned(Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 3, 1 + d), upsideDown),
                V(1), V(1 + d), V(1 + Math.Min(d, 0)), 119 * Math.Abs(d));
        }

        /// <summary>
        /// A cylinder of radius 5 and height 10 and a longer one on the same axis with the radius 5 + <paramref name="d"/>, its
        /// seam turned by 17°. Each half of one cylinder overlaps both halves of the other one, which makes four common faces,
        /// while the halves themselves were kept besides them (they have other vertices than the common faces): no closed
        /// shell came out of both. The result was right all the same where the short cylinder was found inside the long one
        /// as a whole, by a ray; with the long one thinner by 1e-5 it is not, and the intersection was empty.
        /// </summary>
        [TestMethod]
        [DataRow(0.0, false)]
        [DataRow(-1e-6, true)]
        [DataRow(-1e-5, false)]
        [DataRow(-1e-5, true)]
        [DataRow(1e-5, false)]
        public void cylinders_on_the_same_axis_with_turned_seams(double d, bool upsideDown)
        {
            Solid Long() => upsideDown ? Make3D.MakeCylinder(new GeoPoint(0, 0, 15), (5 + d) * Seam, -20 * GeoVector.ZAxis)
                : Make3D.MakeCylinder(new GeoPoint(0, 0, -5), (5 + d) * Seam, 20 * GeoVector.ZAxis);
            double r = 5 + Math.Min(d, 0);
            AssertBooleans(() => Make3D.MakeCylinder(GeoPoint.Origin, 5 * GeoVector.XAxis, 10 * GeoVector.ZAxis), Long,
                250 * Math.PI, 20 * Math.PI * (5 + d) * (5 + d), 10 * Math.PI * r * r, 315 * Math.Abs(d));
        }

        /// <summary>
        /// The intersection of the two cylinders of <see cref="cylinders_on_the_same_axis_with_turned_seams"/> is made of the
        /// common faces, which lie on the inner one of the two cylinders, and the result has the seams of both.
        /// </summary>
        [TestMethod]
        public void the_intersection_of_cylinders_with_turned_seams_lies_on_the_inner_one()
        {
            Solid[] common = Solid.Intersect(Make3D.MakeCylinder(GeoPoint.Origin, 5 * GeoVector.XAxis, 10 * GeoVector.ZAxis),
                Make3D.MakeCylinder(new GeoPoint(0, 0, -5), (5 - 1e-5) * Seam, 20 * GeoVector.ZAxis));
            Assert.AreEqual(1, common.Length);
            Face[] lateral = common[0].Shells[0].Faces.Where(f => f.Surface is CylindricalSurface).ToArray();
            Assert.IsTrue(lateral.Length >= 2);
            foreach (Face face in lateral) Assert.AreEqual(5 - 1e-5, ((ICylinder)face.Surface).Radius, 1e-11);
        }

        /// <summary>
        /// Two frustums on the same cone, the radii of the second one bigger by <paramref name="d"/> and its seam turned;
        /// with <paramref name="longer"/> it reaches beyond both ends of the first one. At d == 1e-5 and -1e-5 there was no
        /// union of the two frustums of the same height: the circles at the ends of the two are 1e-5 apart and connect the
        /// same vertices, but open edges were connected only where they are the same within <see cref="Precision.eps"/>
        /// (1e-6), not within the precision of the operation.
        /// </summary>
        [TestMethod]
        [DataRow(0.0, false, false)]
        [DataRow(1e-6, false, true)]
        [DataRow(1e-5, false, false)]
        [DataRow(-1e-5, false, false)]
        [DataRow(-1e-5, false, true)]
        [DataRow(0.0, true, false)]
        [DataRow(1e-5, true, true)]
        [DataRow(-1e-5, true, false)]
        public void frustums_on_the_same_cone_with_turned_seams(double d, bool longer, bool upsideDown)
        {
            double z0 = longer ? -5 : 0, z1 = longer ? 15 : 10;
            double r0 = 5 - 0.3 * z0 + d, r1 = 5 - 0.3 * z1 + d;
            Solid Second() => upsideDown ? Make3D.MakeCone(new GeoPoint(0, 0, z1), Seam, (z0 - z1) * GeoVector.ZAxis, r1, r0)
                : Make3D.MakeCone(new GeoPoint(0, 0, z0), Seam, (z1 - z0) * GeoVector.ZAxis, r0, r1);
            double m = Math.Min(d, 0);
            AssertBooleans(() => Make3D.MakeCone(GeoPoint.Origin, GeoVector.XAxis, 10 * GeoVector.ZAxis, 5, 2), Second,
                Frustum(5, 2, 10), Frustum(r0, r1, z1 - z0), Frustum(5 + m, 2 + m, 10), 230 * Math.Abs(d));
        }

        /// <summary>
        /// A pin of radius 2 + <paramref name="d"/> in a hole of radius 2 through a cube of 10, from z == <paramref name="z0"/>
        /// to <paramref name="z1"/>: shorter than the hole or longer. The surfaces of pin and hole coincide with opposite
        /// normals. With the pin longer than the hole and thicker by 1e-5 there was no union: the pin meets the planes of the
        /// cube in circles 1e-5 beside the edges of the hole, see <see cref="frustums_on_the_same_cone_with_turned_seams"/>.
        /// </summary>
        [TestMethod]
        [DataRow(0.0, 2.0, 8.0, false)]
        [DataRow(1e-6, 2.0, 8.0, true)]
        [DataRow(1e-5, 2.0, 8.0, false)]
        [DataRow(-1e-5, 2.0, 8.0, false)]
        [DataRow(0.0, -3.0, 13.0, false)]
        [DataRow(1e-6, -3.0, 13.0, false)]
        [DataRow(1e-5, -3.0, 13.0, false)]
        [DataRow(1e-5, -3.0, 13.0, true)]
        [DataRow(-1e-5, -3.0, 13.0, true)]
        public void a_pin_in_a_hole_of_the_same_radius(double d, double z0, double z1, bool upsideDown)
        {
            Solid Cube() => Solid.Subtract(Box(0, 0, 0, 10, 10, 10), Make3D.MakeCylinder(new GeoPoint(5, 5, -1), 2 * GeoVector.XAxis, 12 * GeoVector.ZAxis))[0];
            Solid Pin() => upsideDown ? Make3D.MakeCylinder(new GeoPoint(5, 5, z1), (2 + d) * Seam, (z0 - z1) * GeoVector.ZAxis)
                : Make3D.MakeCylinder(new GeoPoint(5, 5, z0), (2 + d) * Seam, (z1 - z0) * GeoVector.ZAxis);
            double inside = Math.Min(z1, 10) - Math.Max(z0, 0); // the length of the pin in the cube
            double p = Math.Max(d, 0);
            AssertBooleans(Cube, Pin, 1000 - 40 * Math.PI, (z1 - z0) * Math.PI * (2 + d) * (2 + d), inside * Math.PI * ((2 + p) * (2 + p) - 4), 4 * Math.PI * inside * Math.Abs(d));
        }

        /// <summary>
        /// A conical hole through a plate, radius 5 at the bottom and 2 at the top, and a plug on the same cone from
        /// z == <paramref name="z0"/> to <paramref name="z1"/> with the radii bigger by <paramref name="d"/>: shorter than the
        /// hole, flush with the plate or longer than the hole. The longer plug, thicker by 1e-6 or 1e-5, had no union with
        /// the plate, as the pin of <see cref="a_pin_in_a_hole_of_the_same_radius"/>.
        /// </summary>
        [TestMethod]
        [DataRow(0.0, 2.0, 8.0, false)]
        [DataRow(1e-5, 2.0, 8.0, true)]
        [DataRow(-1e-5, 2.0, 8.0, false)]
        [DataRow(0.0, 0.0, 10.0, true)]
        [DataRow(1e-5, 0.0, 10.0, false)]
        [DataRow(-1e-6, 0.0, 10.0, false)]
        [DataRow(0.0, -5.0, 15.0, false)]
        [DataRow(1e-6, -5.0, 15.0, false)]
        [DataRow(1e-5, -5.0, 15.0, false)]
        [DataRow(1e-5, -5.0, 15.0, true)]
        [DataRow(-1e-5, -5.0, 15.0, true)]
        public void a_conical_plug_in_a_conical_hole(double d, double z0, double z1, bool upsideDown)
        {
            Solid Plate() => Solid.Subtract(Box(-10, -10, 0, 20, 20, 10), Make3D.MakeCone(new GeoPoint(0, 0, -5), GeoVector.XAxis, 20 * GeoVector.ZAxis, 6.5, 0.5))[0];
            double r0 = 5 - 0.3 * z0, r1 = 5 - 0.3 * z1; // the radii of the hole at the ends of the plug
            Solid Plug() => upsideDown ? Make3D.MakeCone(new GeoPoint(0, 0, z1), Seam, (z0 - z1) * GeoVector.ZAxis, r1 + d, r0 + d)
                : Make3D.MakeCone(new GeoPoint(0, 0, z0), Seam, (z1 - z0) * GeoVector.ZAxis, r0 + d, r1 + d);
            double c0 = Math.Max(z0, 0), c1 = Math.Min(z1, 10); // the part of the plug in the plate
            double p = Math.Max(d, 0);
            double common = Frustum(5 - 0.3 * c0 + p, 5 - 0.3 * c1 + p, c1 - c0) - Frustum(5 - 0.3 * c0, 5 - 0.3 * c1, c1 - c0);
            AssertBooleans(Plate, Plug, 4000 - Frustum(5, 2, 10), Frustum(r0 + d, r1 + d, z1 - z0), common, 230 * Math.Abs(d));
        }

        /// <summary>
        /// A groove in the top of a plate, half of a torus, and a ring in it whose tube is thicker by <paramref name="d"/>: the
        /// lower half of the ring and the groove coincide with opposite normals, the equators of the ring lie in the top of
        /// the plate along the edges of the groove.
        /// </summary>
        [TestMethod]
        [DataRow(0.0, false)]
        [DataRow(0.0, true)]
        [DataRow(1e-7, true)]
        [DataRow(1e-6, false)]
        [DataRow(-1e-6, true)]
        [DataRow(1e-5, false)]
        [DataRow(1e-5, true)]
        [DataRow(-1e-5, false)]
        public void a_ring_in_a_groove_of_the_same_radius(double d, bool upsideDown)
        {
            Solid Plate() => Solid.Subtract(Box(-6, -6, -3, 12, 12, 3), Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 3, 1))[0];
            double p = Math.Max(d, 0);
            AssertBooleans(Plate, () => SeamTurned(Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 3, 1 + d), upsideDown),
                432 - 3 * Math.PI * Math.PI, 6 * Math.PI * Math.PI * (1 + d) * (1 + d), 3 * Math.PI * Math.PI * ((1 + p) * (1 + p) - 1), 60 * Math.Abs(d));
        }
    }
}
