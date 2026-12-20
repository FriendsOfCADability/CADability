using CADability.GeoObject;

namespace CADability.BooleanSweep
{
    internal enum Operation { AMinusB, BMinusA, Intersect, Union }

    /// <summary>
    /// A pair of solids whose relative position depends on an offset d, with the exact volumes of both and of their common
    /// part as functions of d. d &lt; 0 means overlap (the solids reach into each other by |d|), d &gt; 0 a gap, d == 0 contact.
    /// </summary>
    internal sealed class Variant
    {
        public string Family = "", Name = "";
        public Func<double, Solid> A = null!, B = null!;
        public Func<double, double> VolumeA = null!, VolumeB = null!, Common = null!;
        /// <summary>The solids touch only in a line or a point at d == 0, so their union is not a manifold.</summary>
        public bool LineOrPointContact;
        /// <summary>B lies inside A for d &gt;= 0 and touches its hull at d == 0: A - B is a cavity touching the hull.</summary>
        public bool BInsideA;
        /// <summary>Whether the solids have no common point at the offset d, so they have no union. Mostly this is a gap, d &gt; 0.</summary>
        public Func<double, bool> Disjoint = d => d > 0.0;
        /// <summary>
        /// The area of the faces which are |d| apart. For offsets up to 1e-5 the faces may be taken as coincident, and the result may
        /// be bounded by either of them: a layer of this area and the thickness |d| is accepted as a deviation of the volume. Only
        /// needed where the layer changes the volume without changing the exact result at d == 0, e.g. for two boxes of almost
        /// the same size.
        /// </summary>
        public double NearCoincidentArea;
        /// <summary>
        /// How far an edge of the result may be off one of its faces at the offset d (column <c>seam</c>) as a documented
        /// limitation. A result with an edge more than 1e-8 off one of its faces has the status <c>SEAM</c>, unless it is within
        /// this distance: then it is <c>LIMITATION</c>. Set only where no point lies on all surfaces of a vertex, so that no
        /// vertex can be placed on all of them: a cylinder taken as tangent to a plane within the precision (the vertices of the
        /// line of contact lie on the cylinder, the edges of the box through them are off its side), and a face narrower than
        /// the precision that collapsed into an edge (the chord and the arc of a segment |d| high are one line, |d| off the
        /// cylinder). Describing these exactly needs vertices and edges with a tolerance of their own, see <c>TODO.md</c>.
        /// </summary>
        public Func<double, double> ToleratedSeam = d => 0.0;
    }

    internal sealed class SweepCase
    {
        public Variant Variant = null!;
        public double Offset;
        public Operation Operation;
        public string Id => $"{Variant.Family}/{Variant.Name}/{Offset.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}/{Operation}";

        /// <summary>The exact volume of the result at offset <paramref name="d"/>.</summary>
        public double Expected(double d)
        {
            double a = Variant.VolumeA(d), b = Variant.VolumeB(d), c = Variant.Common(d);
            return Operation switch
            {
                Operation.AMinusB => a - c,
                Operation.BMinusA => b - c,
                Operation.Intersect => c,
                _ => a + b - c,
            };
        }

        /// <summary>
        /// The accepted deviation from <see cref="Expected"/>. For offsets up to 1e-5, i.e. around and below the precision of the
        /// operation, the solids may also be taken as touching: the result at d == 0 is accepted as well.
        /// </summary>
        public double Tolerance
        {
            get
            {
                double e = Expected(Offset);
                double scale = Math.Max(Variant.VolumeA(Offset), Variant.VolumeB(Offset));
                double tol = 1e-7 * scale + 1e-6 * e + 1e-9;
                if (Math.Abs(Offset) <= 1e-5) tol += Math.Abs(e - Expected(0.0)) + Variant.NearCoincidentArea * Math.Abs(Offset);
                return tol;
            }
        }
    }

    internal static class Cases
    {
        public static readonly double[] Offsets = { -2.5e-3, -1e-5, -1e-6, -3e-7, -1e-7, 0.0, 1e-7, 3e-7, 1e-6, 1e-5, 2.5e-3 };

        public static List<SweepCase> All()
        {
            List<SweepCase> res = new List<SweepCase>();
            foreach (Variant v in Variants())
                foreach (double d in Offsets)
                    foreach (Operation op in Enum.GetValues<Operation>())
                        res.Add(new SweepCase { Variant = v, Offset = d, Operation = op });
            return res;
        }

        static Solid Box(double x, double y, double z, double dx, double dy, double dz)
            => Make3D.MakeBox(new GeoPoint(x, y, z), dx * GeoVector.XAxis, dy * GeoVector.YAxis, dz * GeoVector.ZAxis);

        static Solid Cylinder(GeoPoint baseCentre, GeoVector radius, GeoVector height) => Make3D.MakeCylinder(baseCentre, radius, height);

        static IEnumerable<Variant> Variants()
        {
            Func<double, double> cube10 = d => 1000.0;

            // box/box: B lies on the top face of A (z == 10 + d), 5 high
            yield return new Variant { Family = "box-box", Name = "inside-the-face", A = d => Box(0, 0, 0, 10, 10, 10), B = d => Box(2, 2, 10 + d, 6, 6, 5), VolumeA = cube10, VolumeB = d => 180, Common = d => 36 * Math.Max(0, -d) };
            yield return new Variant { Family = "box-box", Name = "over-an-edge", A = d => Box(0, 0, 0, 10, 10, 10), B = d => Box(5, 2, 10 + d, 10, 6, 5), VolumeA = cube10, VolumeB = d => 300, Common = d => 30 * Math.Max(0, -d) };
            yield return new Variant { Family = "box-box", Name = "flush-sides", A = d => Box(0, 0, 0, 10, 10, 10), B = d => Box(0, 0, 10 + d, 10, 10, 5), VolumeA = cube10, VolumeB = d => 500, Common = d => 100 * Math.Max(0, -d) };

            // a box near the face x == 0 of a long bar (issue #168): its face at x == d, it reaches to x == 20
            yield return new Variant
            {
                Family = "long-bar-box", Name = "face-near-the-bar", Disjoint = d => false,
                A = d => Box(0, 0, 0, 40, 3000, 80), B = d => Box(d, -50, 10, 20 - d, 80, 40),
                VolumeA = d => 40 * 3000 * 80, VolumeB = d => (20 - d) * 80 * 40, Common = d => (20 - Math.Max(0, d)) * 30 * 40,
            };

            // cylinders and boxes
            yield return new Variant
            {
                Family = "cylinder-box", Name = "lying-on-the-box", LineOrPointContact = true, ToleratedSeam = NarrowFace,
                A = d => Box(0, 0, 0, 10, 10, 10), B = d => Cylinder(new GeoPoint(-5, 5, 15 + d), 5 * GeoVector.ZAxis, 20 * GeoVector.XAxis),
                VolumeA = cube10, VolumeB = d => 25 * Math.PI * 20, Common = d => 10 * Segment(5, -d),
            };
            yield return new Variant
            {
                Family = "cylinder-box", Name = "standing-on-the-box",
                A = d => Box(0, 0, 0, 10, 10, 10), B = d => Cylinder(new GeoPoint(5, 5, 10 + d), 3 * GeoVector.XAxis, 10 * GeoVector.ZAxis),
                VolumeA = cube10, VolumeB = d => 90 * Math.PI, Common = d => 9 * Math.PI * Math.Max(0, -d),
            };
            yield return new Variant
            {
                Family = "cylinder-box", Name = "inside-on-the-bottom", Disjoint = d => false, LineOrPointContact = true, BInsideA = true,
                ToleratedSeam = NarrowFace,
                A = d => Box(0, 0, 0, 10, 10, 10), B = d => Cylinder(new GeoPoint(2, 5, 3 + d), 3 * GeoVector.ZAxis, 6 * GeoVector.XAxis),
                VolumeA = cube10, VolumeB = d => 54 * Math.PI, Common = d => 6 * (9 * Math.PI - Segment(3, -d)),
            };

            // holes: a cylinder of radius 2 in the box, the blind one from z == 4 to 10 + d, the through one from -d to 10 + d
            yield return new Variant
            {
                Family = "hole", Name = "blind", Disjoint = d => false,
                A = d => Box(0, 0, 0, 10, 10, 10), B = d => Cylinder(new GeoPoint(5, 5, 4), 2 * GeoVector.XAxis, (6 + d) * GeoVector.ZAxis),
                VolumeA = cube10, VolumeB = d => 4 * Math.PI * (6 + d), Common = d => 4 * Math.PI * (Math.Min(10, 10 + d) - 4),
            };
            yield return new Variant
            {
                Family = "hole", Name = "through", Disjoint = d => false,
                A = d => Box(0, 0, 0, 10, 10, 10), B = d => Cylinder(new GeoPoint(5, 5, -d), 2 * GeoVector.XAxis, (10 + 2 * d) * GeoVector.ZAxis),
                VolumeA = cube10, VolumeB = d => 4 * Math.PI * (10 + 2 * d), Common = d => 4 * Math.PI * Math.Min(10, 10 + 2 * d),
            };

            // two cylinders of radius 5
            yield return new Variant
            {
                Family = "cylinder-cylinder", Name = "parallel-axes-apart-by-d", Disjoint = d => false,
                A = d => Cylinder(GeoPoint.Origin, 5 * GeoVector.XAxis, 10 * GeoVector.ZAxis), B = d => Cylinder(new GeoPoint(d, 0, -5), 5 * GeoVector.XAxis, 20 * GeoVector.ZAxis),
                VolumeA = d => 250 * Math.PI, VolumeB = d => 500 * Math.PI, Common = d => 10 * Lens(5, Math.Abs(d)),
            };
            yield return new Variant
            {
                Family = "cylinder-cylinder", Name = "same-axis-radius-5+d", Disjoint = d => false,
                A = d => Cylinder(GeoPoint.Origin, 5 * GeoVector.XAxis, 10 * GeoVector.ZAxis), B = d => Cylinder(new GeoPoint(0, 0, -5), (5 + d) * GeoVector.XAxis, 20 * GeoVector.ZAxis),
                VolumeA = d => 250 * Math.PI, VolumeB = d => 20 * Math.PI * (5 + d) * (5 + d), Common = d => 10 * Math.PI * Math.Pow(Math.Min(5, 5 + d), 2),
            };
            yield return new Variant
            {
                Family = "cylinder-cylinder", Name = "crossing-radius-5+d", Disjoint = d => false,
                A = d => Cylinder(new GeoPoint(0, 0, -10), 5 * GeoVector.XAxis, 20 * GeoVector.ZAxis), B = d => Cylinder(new GeoPoint(-10, 0, 0), (5 + d) * GeoVector.YAxis, 20 * GeoVector.XAxis),
                VolumeA = d => 500 * Math.PI, VolumeB = d => 20 * Math.PI * (5 + d) * (5 + d), Common = d => CrossedCylinders(5, 5 + d),
            };

            // spheres and boxes
            yield return new Variant
            {
                Family = "sphere-box", Name = "on-the-box", LineOrPointContact = true,
                A = d => Box(0, 0, 0, 10, 10, 10), B = d => Make3D.MakeSphere(new GeoPoint(5, 5, 15 + d), 5),
                VolumeA = cube10, VolumeB = d => 500 * Math.PI / 3, Common = d => Cap(5, -d),
            };
            yield return new Variant
            {
                Family = "sphere-box", Name = "inside-on-the-bottom", Disjoint = d => false, LineOrPointContact = true, BInsideA = true,
                A = d => Box(0, 0, 0, 10, 10, 10), B = d => Make3D.MakeSphere(new GeoPoint(5, 5, 4 + d), 4),
                VolumeA = cube10, VolumeB = d => 256 * Math.PI / 3, Common = d => 256 * Math.PI / 3 - Cap(4, -d),
            };

            // a bar with a rounded edge (radius 3 along y at x == 0, z == 0) and a box whose bottom is at z == d, i.e. near the
            // plane the rounding is tangent to (issue #168)
            double barVolume = 100 * (800 - (9 - 9 * Math.PI / 4));
            yield return new Variant
            {
                Family = "fillet-bar-box", Name = "covering-the-rounding", Disjoint = d => false,
                A = d => FilletBar(100), B = d => Box(-1, -50, d, 21, 80, 10),
                VolumeA = d => barVolume, VolumeB = d => 21 * 80 * 10, Common = d => 30 * ProfileArea(-1, 20, d, d + 10),
            };
            yield return new Variant
            {
                Family = "fillet-bar-box", Name = "starting-on-the-rounding", Disjoint = d => false,
                A = d => FilletBar(100), B = d => Box(1.5, -50, d, 18.5, 80, 10),
                VolumeA = d => barVolume, VolumeB = d => 18.5 * 80 * 10, Common = d => 30 * ProfileArea(1.5, 20, d, d + 10),
            };
            yield return new Variant
            {
                Family = "fillet-bar-box", Name = "covering-the-rounding-tilted-3e-8", Disjoint = d => false,
                A = d => FilletBar(100),
                B = d =>
                {
                    Solid box = Box(-1, -50, d, 21, 80, 10);
                    box.Modify(ModOp.Rotate(new GeoPoint(0, -10, d), GeoVector.XAxis, new SweepAngle(3e-8)));
                    return box;
                },
                VolumeA = d => barVolume, VolumeB = d => 21 * 80 * 10, Common = d => 30 * ProfileArea(-1, 20, d, d + 10),
            };

            // the solid of Make3D.Rotate with a BSpline profile (a SurfaceOfRevolution) cut by a box at the height 5 + d. Up to
            // 1.9.2 the solid as the first operand of a difference or an intersection gave no result or a wrong one.
            double revolvedVolume = RevolvedSlice(0, 9);
            yield return new Variant
            {
                Family = "revolved-bspline-box", Name = "cut-at-z-5+d", Disjoint = d => false,
                A = d => RevolvedBSpline(), B = d => Box(-20, -20, 5 + d, 40, 40, 10),
                VolumeA = d => revolvedVolume, VolumeB = d => 40 * 40 * 10, Common = d => RevolvedSlice(5 + d, 15 + d),
            };

            foreach (Variant v in MoreVariants()) yield return v;
            foreach (Variant v in CoincidentRevolvedVariants()) yield return v;
        }

        static Solid Cone(GeoPoint baseCentre, GeoVector height, double r1, double r2)
        {
            GeoVector x = Math.Abs(height.x) < 1e-9 ? GeoVector.XAxis : GeoVector.YAxis;
            return Make3D.MakeCone(baseCentre, x, height, r1, r2);
        }

        /// <summary>The volume of a frustum of height <paramref name="h"/> with the radii <paramref name="r1"/> and <paramref name="r2"/>.</summary>
        static double Frustum(double r1, double r2, double h) => h <= 0 ? 0 : Math.PI * h / 3 * (r1 * r1 + r1 * r2 + r2 * r2);

        static IEnumerable<Variant> MoreVariants()
        {
            Func<double, double> cube10 = d => 1000.0;
            Func<double, double> neg = d => Math.Max(0, -d);

            // cones: a frustum standing on the box, and a cone whose apex touches the box
            yield return new Variant
            {
                Family = "cone-box", Name = "standing-on-the-box",
                A = d => Box(0, 0, 0, 10, 10, 10), B = d => Cone(new GeoPoint(5, 5, 10 + d), 6 * GeoVector.ZAxis, 3, 1),
                VolumeA = cube10, VolumeB = d => Frustum(3, 1, 6), Common = d => Frustum(3, 3 - neg(d) / 3, neg(d)),
            };
            yield return new Variant
            {
                Family = "cone-box", Name = "apex-on-the-box", LineOrPointContact = true,
                A = d => Box(0, 0, 0, 10, 10, 10), B = d => Cone(new GeoPoint(5, 5, 10 + d), 6 * GeoVector.ZAxis, 0, 3),
                VolumeA = cube10, VolumeB = d => Frustum(0, 3, 6), Common = d => Frustum(0, neg(d) / 2, neg(d)),
            };
            yield return new Variant
            {
                Family = "cone-cone", Name = "same-axis-radii+d", Disjoint = d => false, NearCoincidentArea = 230,
                A = d => Cone(GeoPoint.Origin, 10 * GeoVector.ZAxis, 5, 2), B = d => Cone(GeoPoint.Origin, 10 * GeoVector.ZAxis, 5 + d, 2 + d),
                VolumeA = d => Frustum(5, 2, 10), VolumeB = d => Frustum(5 + d, 2 + d, 10), Common = d => Frustum(5 + Math.Min(0, d), 2 + Math.Min(0, d), 10),
            };

            // tori
            yield return new Variant
            {
                Family = "torus-box", Name = "lying-on-the-box", LineOrPointContact = true,
                A = d => Box(0, 0, 0, 10, 10, 10), B = d => Make3D.MakeTorus(new GeoPoint(5, 5, 11 + d), GeoVector.ZAxis, 3, 1),
                VolumeA = cube10, VolumeB = d => 2 * Math.PI * Math.PI * 3, Common = d => 2 * Math.PI * 3 * Segment(1, -d),
            };
            yield return new Variant
            {
                Family = "torus-torus", Name = "same-centre-line-radius-1+d", Disjoint = d => false,
                A = d => Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 3, 1), B = d => Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 3, 1 + d),
                VolumeA = d => 2 * Math.PI * Math.PI * 3, VolumeB = d => 2 * Math.PI * Math.PI * 3 * (1 + d) * (1 + d), Common = d => 2 * Math.PI * Math.PI * 3 * Math.Pow(1 + Math.Min(0, d), 2),
            };

            // spheres
            yield return new Variant
            {
                Family = "sphere-sphere", Name = "same-centre-radius-5+d", Disjoint = d => false,
                A = d => Make3D.MakeSphere(GeoPoint.Origin, 5), B = d => Make3D.MakeSphere(GeoPoint.Origin, 5 + d),
                VolumeA = d => 500 * Math.PI / 3, VolumeB = d => 4 * Math.PI / 3 * Math.Pow(5 + d, 3), Common = d => 4 * Math.PI / 3 * Math.Pow(5 + Math.Min(0, d), 3),
            };
            yield return new Variant
            {
                Family = "sphere-sphere", Name = "touching", LineOrPointContact = true,
                A = d => Make3D.MakeSphere(GeoPoint.Origin, 5), B = d => Make3D.MakeSphere(new GeoPoint(10 + d, 0, 0), 5),
                VolumeA = d => 500 * Math.PI / 3, VolumeB = d => 500 * Math.PI / 3, Common = d => 2 * Cap(5, -d / 2),
            };
            yield return new Variant
            {
                Family = "sphere-cylinder", Name = "sphere-radius-5+d-in-the-cylinder", Disjoint = d => false, LineOrPointContact = true, BInsideA = true,
                A = d => Cylinder(new GeoPoint(0, 0, -10), 5 * GeoVector.XAxis, 20 * GeoVector.ZAxis), B = d => Make3D.MakeSphere(GeoPoint.Origin, 5 + d),
                VolumeA = d => 500 * Math.PI, VolumeB = d => 4 * Math.PI / 3 * Math.Pow(5 + d, 3),
                Common = d => 4 * Math.PI / 3 * (Math.Pow(5 + d, 3) - (d > 0 ? Math.Pow((5 + d) * (5 + d) - 25, 1.5) : 0)),
            };
            yield return new Variant
            {
                Family = "sphere-box", Name = "in-a-corner", LineOrPointContact = true, BInsideA = true, Disjoint = d => false,
                A = d => Box(0, 0, 0, 10, 10, 10), B = d => Make3D.MakeSphere(new GeoPoint(3 + d, 3 + d, 3 + d), 3),
                VolumeA = cube10, VolumeB = d => 36 * Math.PI, Common = d => 36 * Math.PI - 3 * Cap(3, -d),
            };

            // boxes
            yield return new Variant
            {
                Family = "box-box", Name = "in-a-corner", BInsideA = true, Disjoint = d => false, NearCoincidentArea = 75,
                A = d => Box(0, 0, 0, 10, 10, 10), B = d => Box(5, 5, 5, 5 + d, 5 + d, 5 + d),
                VolumeA = cube10, VolumeB = d => Math.Pow(5 + d, 3), Common = d => Math.Pow(5 + Math.Min(0, d), 3),
            };
            yield return new Variant
            {
                Family = "box-box", Name = "window-through", Disjoint = d => false, BInsideA = true,
                A = d => Box(0, 0, 0, 10, 10, 10), B = d => Box(3, -d, 2, 4, 10 + 2 * d, 6),
                VolumeA = cube10, VolumeB = d => 24 * (10 + 2 * d), Common = d => 24 * Math.Min(10, 10 + 2 * d),
            };
            yield return new Variant
            {
                Family = "box-box", Name = "pocket-to-the-bottom", Disjoint = d => false, NearCoincidentArea = 36,
                A = d => Box(0, 0, 0, 10, 10, 10), B = d => Box(2, 2, d, 6, 6, 12),
                VolumeA = cube10, VolumeB = d => 36 * 12, Common = d => 36 * (10 - Math.Max(0, d)),
            };
            yield return new Variant
            {
                Family = "box-box", Name = "same-box-size-10+d", Disjoint = d => false, NearCoincidentArea = 600,
                A = d => Box(0, 0, 0, 10, 10, 10), B = d => Box(0, 0, 0, 10 + d, 10 + d, 10 + d),
                VolumeA = cube10, VolumeB = d => Math.Pow(10 + d, 3), Common = d => Math.Pow(10 + Math.Min(0, d), 3),
            };
            yield return new Variant
            {
                Family = "box-box", Name = "crossing-with-flush-top", Disjoint = d => false,
                A = d => Box(0, 0, 0, 10, 10, 10), B = d => Box(-5, 3, 5, 20, 4, 5 + d),
                VolumeA = cube10, VolumeB = d => 80 * (5 + d), Common = d => 40 * (5 + Math.Min(0, d)),
            };
            yield return new Variant
            {
                Family = "box-box", Name = "edge-on-the-face", LineOrPointContact = true,
                A = d => Box(0, 0, 0, 10, 10, 10),
                B = d =>
                {
                    Solid box = Box(0, 2, 0, 4, 6, 4);
                    box.Modify(ModOp.Rotate(GeoPoint.Origin, GeoVector.YAxis, new SweepAngle(-Math.PI / 4)));
                    box.Modify(ModOp.Translate(5, 0, 10 + d));
                    return box;
                },
                VolumeA = cube10, VolumeB = d => 96, Common = d => 6 * neg(d) * neg(d),
            };
            yield return new Variant
            {
                Family = "box-box", Name = "inside-the-face-tilted-1e-6",
                A = d => Box(0, 0, 0, 10, 10, 10),
                B = d =>
                {
                    Solid box = Box(2, 2, 10 + d, 6, 6, 5);
                    box.Modify(ModOp.Rotate(new GeoPoint(5, 5, 10 + d), GeoVector.XAxis, new SweepAngle(1e-6)));
                    return box;
                },
                VolumeA = cube10, VolumeB = d => 180, Common = d => 36 * neg(d),
            };

            // cylinders
            yield return new Variant
            {
                Family = "cylinder-box", Name = "tangent-to-the-sides-radius-5+d", Disjoint = d => false, ToleratedSeam = TangentWithinThePrecision,
                A = d => Box(0, 0, 0, 10, 10, 10), B = d => Cylinder(new GeoPoint(5, 5, -5), (5 + d) * GeoVector.XAxis, 20 * GeoVector.ZAxis),
                VolumeA = cube10, VolumeB = d => 20 * Math.PI * (5 + d) * (5 + d), Common = d => 10 * (Math.PI * (5 + d) * (5 + d) - 4 * Segment(5 + d, d)),
            };
            yield return new Variant
            {
                Family = "cylinder-box", Name = "axis-in-the-face", Disjoint = d => false,
                A = d => Box(0, 0, 0, 10, 10, 10), B = d => Cylinder(new GeoPoint(-5, 5, 10 + d), 3 * GeoVector.YAxis, 20 * GeoVector.XAxis),
                VolumeA = cube10, VolumeB = d => 180 * Math.PI, Common = d => 10 * Segment(3, 3 - d),
            };
            yield return new Variant
            {
                Family = "cylinder-cylinder", Name = "end-to-end",
                A = d => Cylinder(GeoPoint.Origin, 5 * GeoVector.XAxis, 10 * GeoVector.ZAxis), B = d => Cylinder(new GeoPoint(0, 0, 10 + d), 5 * GeoVector.XAxis, 10 * GeoVector.ZAxis),
                VolumeA = d => 250 * Math.PI, VolumeB = d => 250 * Math.PI, Common = d => 25 * Math.PI * neg(d),
            };
            yield return new Variant
            {
                Family = "cylinder-cylinder", Name = "end-to-end-radius-3",
                A = d => Cylinder(GeoPoint.Origin, 5 * GeoVector.XAxis, 10 * GeoVector.ZAxis), B = d => Cylinder(new GeoPoint(0, 0, 10 + d), 3 * GeoVector.YAxis, 10 * GeoVector.ZAxis),
                VolumeA = d => 250 * Math.PI, VolumeB = d => 90 * Math.PI, Common = d => 9 * Math.PI * neg(d),
            };
            yield return new Variant
            {
                Family = "cylinder-box", Name = "tangent-to-the-sides-seam-turned", ToleratedSeam = TangentWithinThePrecision,
                A = d => Box(0, 0, 0, 10, 10, 10), B = d => Cylinder(new GeoPoint(5, 5, -5), (5 + d) * new GeoVector(Math.Cos(0.5), Math.Sin(0.5), 0), 20 * GeoVector.ZAxis),
                VolumeA = cube10, VolumeB = d => 20 * Math.PI * (5 + d) * (5 + d), Common = d => 10 * (Math.PI * (5 + d) * (5 + d) - 4 * Segment(5 + d, d)),
                Disjoint = d => false,
            };
            yield return new Variant
            {
                Family = "cylinder-box", Name = "hole-tangent-to-a-side", ToleratedSeam = TangentWithinThePrecision,
                A = d => Box(0, 0, 0, 10, 10, 10), B = d => Cylinder(new GeoPoint(3 - d, 5, -5), 3 * new GeoVector(Math.Cos(0.5), Math.Sin(0.5), 0), 20 * GeoVector.ZAxis),
                VolumeA = cube10, VolumeB = d => 180 * Math.PI, Common = d => 10 * (9 * Math.PI - Segment(3, d)),
                Disjoint = d => false,
            };
            yield return new Variant
            {
                Family = "cylinder-box", Name = "standing-flush-with-the-edges",
                A = d => Box(0, 0, 0, 10, 10, 10), B = d => Cylinder(new GeoPoint(5, 5, 10 + d), 5 * new GeoVector(Math.Cos(0.5), Math.Sin(0.5), 0), 10 * GeoVector.ZAxis),
                VolumeA = cube10, VolumeB = d => 250 * Math.PI, Common = d => 25 * Math.PI * neg(d),
            };
            yield return new Variant
            {
                Family = "cylinder-box", Name = "lying-on-the-box-seam-turned", LineOrPointContact = true,
                A = d => Box(0, 0, 0, 10, 10, 10), B = d => Cylinder(new GeoPoint(-5, 5, 15 + d), 5 * new GeoVector(0, Math.Cos(0.5), Math.Sin(0.5)), 20 * GeoVector.XAxis),
                VolumeA = cube10, VolumeB = d => 25 * Math.PI * 20, Common = d => 10 * Segment(5, -d),
            };
            yield return new Variant
            {
                Family = "cylinder-cylinder", Name = "side-by-side", LineOrPointContact = true, ToleratedSeam = NarrowFace,
                A = d => Cylinder(GeoPoint.Origin, 5 * GeoVector.XAxis, 10 * GeoVector.ZAxis), B = d => Cylinder(new GeoPoint(8 + d, 0, 2), 3 * GeoVector.YAxis, 10 * GeoVector.ZAxis),
                VolumeA = d => 250 * Math.PI, VolumeB = d => 90 * Math.PI, Common = d => 8 * TwoCircles(5, 3, 8 + d),
            };
            yield return new Variant
            {
                Family = "cylinder-cylinder", Name = "inside-touching-in-a-line", BInsideA = true,
                A = d => Cylinder(GeoPoint.Origin, 5 * GeoVector.XAxis, 10 * GeoVector.ZAxis), B = d => Cylinder(new GeoPoint(2 - d, 0, 2), 3 * GeoVector.YAxis, 6 * GeoVector.ZAxis),
                VolumeA = d => 250 * Math.PI, VolumeB = d => 54 * Math.PI, Common = d => 6 * TwoCircles(5, 3, 2 - d),
                Disjoint = d => false,
            };
            yield return new Variant
            {
                Family = "sphere-sphere", Name = "inside-touching-in-a-point", BInsideA = true,
                A = d => Make3D.MakeSphere(GeoPoint.Origin, 5), B = d => Make3D.MakeSphere(new GeoPoint(0.6 * (3 - d), 0, 0.8 * (3 - d)), 2),
                VolumeA = d => 500 * Math.PI / 3, VolumeB = d => 32 * Math.PI / 3, Common = d => TwoSpheres(5, 2, 3 - d),
                Disjoint = d => false,
            };
            yield return new Variant
            {
                Family = "torus-cylinder", Name = "cylinder-radius-2+d-in-the-torus", LineOrPointContact = true,
                A = d => Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 3, 1), B = d => Cylinder(new GeoPoint(0, 0, -5), (2 + d) * GeoVector.XAxis, 10 * GeoVector.ZAxis),
                VolumeA = d => 2 * Math.PI * Math.PI * 3, VolumeB = d => 10 * Math.PI * (2 + d) * (2 + d),
                Common = d => d <= 0 ? 0 : Simpson(rho => 4 * Math.PI * rho * Math.Sqrt(Math.Max(0, 1 - (rho - 3) * (rho - 3))), 2, 2 + d, 2000),
                Disjoint = d => d < 0.0,
            };
            // the boxes of box-box, turned in space: no face is parallel to a coordinate plane
            ModOp turned = ModOp.Rotate(new GeoPoint(1, 2, 3), new GeoVector(1, 2, 3), new SweepAngle(0.7));
            Solid Turned(Solid s) { s.Modify(turned); return s; }
            yield return new Variant { Family = "box-box-turned", Name = "inside-the-face", A = d => Turned(Box(0, 0, 0, 10, 10, 10)), B = d => Turned(Box(2, 2, 10 + d, 6, 6, 5)), VolumeA = cube10, VolumeB = d => 180, Common = d => 36 * Math.Max(0, -d) };
            yield return new Variant { Family = "box-box-turned", Name = "over-an-edge", A = d => Turned(Box(0, 0, 0, 10, 10, 10)), B = d => Turned(Box(5, 2, 10 + d, 10, 6, 5)), VolumeA = cube10, VolumeB = d => 300, Common = d => 30 * Math.Max(0, -d) };
            yield return new Variant { Family = "box-box-turned", Name = "flush-sides", A = d => Turned(Box(0, 0, 0, 10, 10, 10)), B = d => Turned(Box(0, 0, 10 + d, 10, 10, 5)), VolumeA = cube10, VolumeB = d => 500, Common = d => 100 * Math.Max(0, -d) };
            yield return new Variant
            {
                Family = "box-box-turned", Name = "in-a-corner", BInsideA = true, Disjoint = d => false, NearCoincidentArea = 75,
                A = d => Turned(Box(0, 0, 0, 10, 10, 10)), B = d => Turned(Box(5, 5, 5, 5 + d, 5 + d, 5 + d)),
                VolumeA = cube10, VolumeB = d => Math.Pow(5 + d, 3), Common = d => Math.Pow(5 + Math.Min(0, d), 3),
            };
            yield return new Variant
            {
                Family = "cylinder-box-turned", Name = "standing-on-the-box",
                A = d => Turned(Box(0, 0, 0, 10, 10, 10)), B = d => Turned(Cylinder(new GeoPoint(5, 5, 10 + d), 3 * GeoVector.XAxis, 10 * GeoVector.ZAxis)),
                VolumeA = cube10, VolumeB = d => 90 * Math.PI, Common = d => 9 * Math.PI * Math.Max(0, -d),
            };
            yield return new Variant
            {
                Family = "cylinder-box-turned", Name = "through-hole",
                A = d => Turned(Box(0, 0, 0, 10, 10, 10)), B = d => Turned(Cylinder(new GeoPoint(5, 5, -d), 2 * GeoVector.XAxis, (10 + 2 * d) * GeoVector.ZAxis)),
                VolumeA = cube10, VolumeB = d => 4 * Math.PI * (10 + 2 * d), Common = d => 4 * Math.PI * Math.Min(10, 10 + 2 * d),
                Disjoint = d => false,
            };
            // a pin of radius 2 + d in a hole of radius 2 through the cube, its ends flush with the cube
            yield return new Variant
            {
                Family = "pin-in-hole", Name = "flush-pin-radius-2+d", Disjoint = d => d < 0.0, NearCoincidentArea = 126,
                A = d => Solid.Subtract(Box(0, 0, 0, 10, 10, 10), Cylinder(new GeoPoint(5, 5, -1), 2 * GeoVector.XAxis, 12 * GeoVector.ZAxis))[0],
                B = d => Cylinder(new GeoPoint(5, 5, 0), (2 + d) * GeoVector.YAxis, 10 * GeoVector.ZAxis),
                VolumeA = d => 1000 - 40 * Math.PI, VolumeB = d => 10 * Math.PI * (2 + d) * (2 + d), Common = d => 10 * Math.PI * (Math.Pow(2 + Math.Max(0, d), 2) - 4),
            };
        }

        /// <summary>The unit vector in the xy plane at <paramref name="degrees"/> from the x-axis: where the seam of a solid of revolution starts.</summary>
        static GeoVector SeamAt(double degrees) => new GeoVector(Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180), 0);

        /// <summary>The solid turned by 17° about the z-axis and, with <paramref name="upsideDown"/>, by 180° about the x-axis before.</summary>
        static Solid SeamTurned(Solid solid, bool upsideDown = false)
        {
            if (upsideDown) solid.Modify(ModOp.Rotate(GeoPoint.Origin, GeoVector.XAxis, SweepAngle.Deg(180)));
            solid.Modify(ModOp.Rotate(GeoPoint.Origin, GeoVector.ZAxis, SweepAngle.Deg(17)));
            return solid;
        }

        /// <summary>
        /// Solids of revolution whose surfaces coincide within the precision (they are |d| apart), with the seams of the two
        /// surfaces in different places and the axes also opposite, and with opposite normals: a plug in a hole, a ring in a
        /// groove. For spheres with the same orientation this is <c>sphere-sphere/same-centre-radius-5+d</c>.
        /// </summary>
        static IEnumerable<Variant> CoincidentRevolvedVariants()
        {
            Func<double, double> pos = d => Math.Max(0, d), neg = d => Math.Min(0, d);

            // the same orientation: B is A with the radius changed by d
            foreach (bool upsideDown in new[] { false, true })
            {
                string suffix = upsideDown ? "-upside-down" : "-seam-turned";
                yield return new Variant
                {
                    Family = "cylinder-cylinder", Name = "same-axis-radius-5+d" + suffix, Disjoint = d => false,
                    A = d => Cylinder(GeoPoint.Origin, 5 * GeoVector.XAxis, 10 * GeoVector.ZAxis),
                    B = d => upsideDown ? Cylinder(new GeoPoint(0, 0, 15), (5 + d) * SeamAt(17), -20 * GeoVector.ZAxis) : Cylinder(new GeoPoint(0, 0, -5), (5 + d) * SeamAt(17), 20 * GeoVector.ZAxis),
                    VolumeA = d => 250 * Math.PI, VolumeB = d => 20 * Math.PI * (5 + d) * (5 + d), Common = d => 10 * Math.PI * Math.Pow(5 + neg(d), 2),
                };
                yield return new Variant
                {
                    Family = "cone-cone", Name = "same-axis-radii+d" + suffix, Disjoint = d => false, NearCoincidentArea = 230,
                    A = d => Cone(GeoPoint.Origin, 10 * GeoVector.ZAxis, 5, 2),
                    B = d => upsideDown ? Make3D.MakeCone(new GeoPoint(0, 0, 10), SeamAt(17), -10 * GeoVector.ZAxis, 2 + d, 5 + d) : Make3D.MakeCone(GeoPoint.Origin, SeamAt(17), 10 * GeoVector.ZAxis, 5 + d, 2 + d),
                    VolumeA = d => Frustum(5, 2, 10), VolumeB = d => Frustum(5 + d, 2 + d, 10), Common = d => Frustum(5 + neg(d), 2 + neg(d), 10),
                };
                // B is longer than A at both ends, on the same cone: no coincident planes
                yield return new Variant
                {
                    Family = "cone-cone", Name = "longer-cone-radii+d" + suffix, Disjoint = d => false,
                    A = d => Cone(GeoPoint.Origin, 10 * GeoVector.ZAxis, 5, 2),
                    B = d => upsideDown ? Make3D.MakeCone(new GeoPoint(0, 0, 15), SeamAt(17), -20 * GeoVector.ZAxis, 0.5 + d, 6.5 + d) : Make3D.MakeCone(new GeoPoint(0, 0, -5), SeamAt(17), 20 * GeoVector.ZAxis, 6.5 + d, 0.5 + d),
                    VolumeA = d => Frustum(5, 2, 10), VolumeB = d => Frustum(6.5 + d, 0.5 + d, 20), Common = d => Frustum(5 + neg(d), 2 + neg(d), 10),
                };
                yield return new Variant
                {
                    Family = "torus-torus", Name = "same-centre-line-radius-1+d" + suffix, Disjoint = d => false,
                    A = d => Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 3, 1), B = d => SeamTurned(Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 3, 1 + d), upsideDown),
                    VolumeA = d => 2 * Math.PI * Math.PI * 3, VolumeB = d => 2 * Math.PI * Math.PI * 3 * (1 + d) * (1 + d), Common = d => 2 * Math.PI * Math.PI * 3 * Math.Pow(1 + neg(d), 2),
                };
                // the seams of the spheres meet only in the poles
                yield return new Variant
                {
                    Family = "sphere-sphere", Name = "same-centre-radius-5+d" + suffix, Disjoint = d => false,
                    A = d => Make3D.MakeSphere(GeoPoint.Origin, 5), B = d => SeamTurned(Make3D.MakeSphere(GeoPoint.Origin, 5 + d), upsideDown),
                    VolumeA = d => 4 * Math.PI / 3 * 125, VolumeB = d => 4 * Math.PI / 3 * Math.Pow(5 + d, 3), Common = d => 4 * Math.PI / 3 * Math.Pow(5 + neg(d), 3),
                };
            }

            // opposite normals: B fills a hole, a groove or a cavity of A and is bigger by d. For d < 0 there is a gap.
            foreach (bool upsideDown in new[] { false, true })
            {
                string suffix = upsideDown ? "-upside-down" : "";
                // a pin of radius 2 + d in a hole of radius 2 through the cube, shorter than the hole and longer than it
                yield return new Variant
                {
                    Family = "pin-in-hole", Name = "short-pin-radius-2+d" + suffix, Disjoint = d => d < 0.0, NearCoincidentArea = 76,
                    A = d => Solid.Subtract(Box(0, 0, 0, 10, 10, 10), Cylinder(new GeoPoint(5, 5, -1), 2 * GeoVector.XAxis, 12 * GeoVector.ZAxis))[0],
                    B = d => upsideDown ? Cylinder(new GeoPoint(5, 5, 8), (2 + d) * SeamAt(17), -6 * GeoVector.ZAxis) : Cylinder(new GeoPoint(5, 5, 2), (2 + d) * SeamAt(17), 6 * GeoVector.ZAxis),
                    VolumeA = d => 1000 - 40 * Math.PI, VolumeB = d => 6 * Math.PI * (2 + d) * (2 + d), Common = d => 6 * Math.PI * (Math.Pow(2 + pos(d), 2) - 4),
                };
                yield return new Variant
                {
                    Family = "pin-in-hole", Name = "long-pin-radius-2+d" + suffix, Disjoint = d => d < 0.0, NearCoincidentArea = 126,
                    A = d => Solid.Subtract(Box(0, 0, 0, 10, 10, 10), Cylinder(new GeoPoint(5, 5, -1), 2 * GeoVector.XAxis, 12 * GeoVector.ZAxis))[0],
                    B = d => upsideDown ? Cylinder(new GeoPoint(5, 5, 13), (2 + d) * SeamAt(17), -16 * GeoVector.ZAxis) : Cylinder(new GeoPoint(5, 5, -3), (2 + d) * SeamAt(17), 16 * GeoVector.ZAxis),
                    VolumeA = d => 1000 - 40 * Math.PI, VolumeB = d => 16 * Math.PI * (2 + d) * (2 + d), Common = d => 10 * Math.PI * (Math.Pow(2 + pos(d), 2) - 4),
                };
                // a conical hole through a plate, radius 5 at the bottom and 2 at the top, and a plug on the same cone with the
                // radii bigger by d: shorter than the hole, flush with the plate, and longer than the hole
                Func<double, Solid> plate = d => Solid.Subtract(Box(-10, -10, 0, 20, 20, 10), Cone(new GeoPoint(0, 0, -5), 20 * GeoVector.ZAxis, 6.5, 0.5))[0];
                foreach ((string name, double z0, double z1, double area) in new[] { ("short", 2.0, 8.0, 138.0), ("flush", 0.0, 10.0, 230.0), ("long", -5.0, 15.0, 230.0) })
                {
                    double r0 = 5 - 0.3 * z0, r1 = 5 - 0.3 * z1; // the radii of the hole at the ends of the plug
                    double c0 = Math.Max(z0, 0), c1 = Math.Min(z1, 10); // the part of the plug in the plate
                    yield return new Variant
                    {
                        Family = "cone-in-hole", Name = name + "-plug-radii+d" + suffix, Disjoint = d => d < 0.0, NearCoincidentArea = area,
                        A = plate,
                        B = d => upsideDown ? Make3D.MakeCone(new GeoPoint(0, 0, z1), SeamAt(17), (z0 - z1) * GeoVector.ZAxis, r1 + d, r0 + d) : Make3D.MakeCone(new GeoPoint(0, 0, z0), SeamAt(17), (z1 - z0) * GeoVector.ZAxis, r0 + d, r1 + d),
                        VolumeA = d => 4000 - Frustum(5, 2, 10), VolumeB = d => Frustum(r0 + d, r1 + d, z1 - z0),
                        Common = d => Frustum(5 - 0.3 * c0 + pos(d), 5 - 0.3 * c1 + pos(d), c1 - c0) - Frustum(5 - 0.3 * c0, 5 - 0.3 * c1, c1 - c0),
                    };
                }
                // a groove in the top of a plate, half of a torus, and a ring in it whose tube is thicker by d
                yield return new Variant
                {
                    Family = "torus-in-groove", Name = "ring-radius-1+d" + suffix, Disjoint = d => d < 0.0, NearCoincidentArea = 60,
                    A = d => Solid.Subtract(Box(-6, -6, -3, 12, 12, 3), Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 3, 1))[0],
                    B = d => SeamTurned(Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 3, 1 + d), upsideDown),
                    VolumeA = d => 432 - 3 * Math.PI * Math.PI, VolumeB = d => 6 * Math.PI * Math.PI * (1 + d) * (1 + d), Common = d => 3 * Math.PI * Math.PI * (Math.Pow(1 + pos(d), 2) - 1),
                };
            }
        }

        /// <summary>
        /// The solid of <see cref="Make3D.Rotate"/> of the profile Line, BSpline through (10,0,0), (12,0,3), (11,0,6), (10,0,9), Line,
        /// Line in the xz plane, a full turn about the z axis: its side is a <see cref="SurfaceOfRevolution"/>.
        /// </summary>
        static Solid RevolvedBSpline()
        {
            GeoObject.Path path = GeoObject.Path.Construct();
            path.Set(new ICurve[] { Line.TwoPoints(new GeoPoint(0, 0, 0), new GeoPoint(10, 0, 0)), RevolvedProfile(),
                Line.TwoPoints(new GeoPoint(10, 0, 9), new GeoPoint(0, 0, 9)), Line.TwoPoints(new GeoPoint(0, 0, 9), new GeoPoint(0, 0, 0)) });
            Face face = Face.MakeFace(new GeoObjectList(path));
            return (Solid)Make3D.Rotate(face, new Axis(GeoPoint.Origin, GeoVector.ZAxis), SweepAngle.Full, 0.0, null);
        }

        static ICurve RevolvedProfile()
        {
            BSpline bsp = BSpline.Construct();
            bsp.ThroughPoints(new[] { new GeoPoint(10, 0, 0), new GeoPoint(12, 0, 3), new GeoPoint(11, 0, 6), new GeoPoint(10, 0, 9) }, 3, false);
            return bsp;
        }

        /// <summary>The radius of <see cref="RevolvedBSpline"/> at the height <paramref name="z"/> (z rises along the BSpline).</summary>
        static double RevolvedRadius(ICurve revolvedProfile, double z)
        {
            double lo = 0.0, hi = 1.0;
            for (int i = 0; i < 60; i++)
            {
                double m = (lo + hi) / 2.0;
                if (revolvedProfile.PointAt(m).z < z) lo = m; else hi = m;
            }
            return revolvedProfile.PointAt((lo + hi) / 2.0).x;
        }

        /// <summary>The volume of <see cref="RevolvedBSpline"/> between the heights <paramref name="z0"/> and <paramref name="z1"/>.</summary>
        static double RevolvedSlice(double z0, double z1)
        {
            z0 = Math.Max(0, z0);
            z1 = Math.Min(9, z1);
            if (z1 <= z0) return 0;
            ICurve profile = RevolvedProfile(); // one per call: the cases run in parallel
            return Simpson(z => Math.PI * Math.Pow(RevolvedRadius(profile, z), 2), z0, z1, 2000);
        }

        /// <summary>A bar of 40 x 20 along y from 0 to <paramref name="length"/>, its edge along y at x == 0, z == 0 rounded with radius 3.</summary>
        static Solid FilletBar(double length)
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
            return (Solid)Make3D.MakePrism(profile, length * GeoVector.YAxis, null);
        }

        /// <summary>The area of the segment of a circle of radius <paramref name="r"/> cut off at the depth <paramref name="h"/>.</summary>
        /// <summary>
        /// <see cref="Variant.ToleratedSeam"/> of a cylinder which is tangent to a plane at d == 0: within the precision (up to
        /// 1e-5) it is taken as touching the plane in a line, although for d &lt; 0 the two are |d| apart and for d &gt; 0 they
        /// cross beside that line.
        /// </summary>
        static double TangentWithinThePrecision(double d) => Math.Abs(d) <= 1e-5 ? Math.Abs(d) : 0.0;

        /// <summary>
        /// <see cref="Variant.ToleratedSeam"/> of a cylinder reaching |d| into a plane face: up to the precision (1e-5) the
        /// segment of the cylinder cut off by the plane may collapse into one edge, |d| off the cylinder.
        /// </summary>
        static double NarrowFace(double d) => d < 0.0 && d >= -1e-5 ? -d : 0.0;

        static double Segment(double r, double h)
        {
            if (h <= 0) return 0;
            if (h >= 2 * r) return Math.PI * r * r;
            return r * r * Math.Acos((r - h) / r) - (r - h) * Math.Sqrt(2 * r * h - h * h);
        }

        /// <summary>The volume of the cap of a sphere of radius <paramref name="r"/> of height <paramref name="h"/>.</summary>
        static double Cap(double r, double h) => h <= 0 ? 0 : Math.PI * h * h * (3 * r - h) / 3;

        /// <summary>The common area of two circles with the radii <paramref name="r1"/> and <paramref name="r2"/> whose centres are <paramref name="s"/> apart.</summary>
        static double TwoCircles(double r1, double r2, double s)
        {
            if (s >= r1 + r2) return 0;
            if (s <= Math.Abs(r1 - r2)) return Math.PI * Math.Pow(Math.Min(r1, r2), 2);
            double x = (s * s + r1 * r1 - r2 * r2) / (2 * s); // the distance of the common chord from the first centre
            return Segment(r1, r1 - x) + Segment(r2, r2 - (s - x));
        }

        /// <summary>The common volume of two spheres with the radii <paramref name="r1"/> and <paramref name="r2"/> whose centres are <paramref name="s"/> apart.</summary>
        static double TwoSpheres(double r1, double r2, double s)
        {
            if (s >= r1 + r2) return 0;
            if (s <= Math.Abs(r1 - r2)) return 4 * Math.PI / 3 * Math.Pow(Math.Min(r1, r2), 3);
            double x = (s * s + r1 * r1 - r2 * r2) / (2 * s);
            return Cap(r1, r1 - x) + Cap(r2, r2 - (s - x));
        }

        /// <summary>The common area of two circles of radius <paramref name="r"/> whose centres are <paramref name="s"/> apart.</summary>
        static double Lens(double r, double s) => s >= 2 * r ? 0 : 2 * r * r * Math.Acos(s / (2 * r)) - s / 2 * Math.Sqrt(4 * r * r - s * s);

        /// <summary>
        /// The common volume of two long cylinders with the radii <paramref name="r1"/> and <paramref name="r2"/> whose axes cross at
        /// right angles: the integral of 4 sqrt(r1² - y²) sqrt(r2² - y²) over |y| &lt; min(r1, r2), with y = m sin t.
        /// </summary>
        static double CrossedCylinders(double r1, double r2)
        {
            double m = Math.Min(r1, r2);
            double f(double t)
            {
                double y = m * Math.Sin(t);
                return 4 * Math.Sqrt(Math.Max(0, r1 * r1 - y * y)) * Math.Sqrt(Math.Max(0, r2 * r2 - y * y)) * m * Math.Cos(t);
            }
            return Simpson(f, -Math.PI / 2, Math.PI / 2, 20000);
        }

        /// <summary>
        /// The area of the profile of <see cref="FilletBar"/> (x in 0..40, z in 0..20, without the corner outside the rounding of radius 3
        /// at the origin) inside the rectangle x in <paramref name="x0"/>..<paramref name="x1"/>, z in <paramref name="z0"/>..<paramref name="z1"/>.
        /// </summary>
        static double ProfileArea(double x0, double x1, double z0, double z1)
        {
            double rect = Math.Max(0, Math.Min(x1, 40) - Math.Max(x0, 0)) * Math.Max(0, Math.Min(z1, 20) - Math.Max(z0, 0));
            // the corner below the arc: x = 3 - 3 cos t, z from 0 to 3 - 3 sin t, t in 0..pi/2
            double ta = Math.Acos(Math.Clamp((3 - Math.Clamp(x0, 0, 3)) / 3, -1, 1));
            double tb = Math.Acos(Math.Clamp((3 - Math.Clamp(x1, 0, 3)) / 3, -1, 1));
            if (tb <= ta) return rect;
            double corner = Simpson(t =>
            {
                double zc = 3 - 3 * Math.Sin(t);
                double len = Math.Max(0, Math.Min(z1, zc) - Math.Max(z0, 0));
                return len * 3 * Math.Sin(t); // dx = 3 sin t dt
            }, ta, tb, 20000);
            return rect - corner;
        }

        static double Simpson(Func<double, double> f, double a, double b, int n)
        {
            double h = (b - a) / n, s = f(a) + f(b);
            for (int i = 1; i < n; i++) s += f(a + i * h) * (i % 2 == 1 ? 4 : 2);
            return s * h / 3;
        }
    }
}
