using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// Boolean operations of a solid of <see cref="Make3D.Rotate"/> with a BSpline in its profile (a
    /// <see cref="SurfaceOfRevolution"/>) and a box. The exact volumes come from integrating the profile: every horizontal
    /// slice of the solid is a disk, intersected with the rectangle of the box.
    /// <para>
    /// Up to 1.9.2 the solid as the first operand of <see cref="Solid.Subtract"/> or <see cref="Solid.Intersect"/> gave no
    /// result or a wrong one. Its faces on the <see cref="SurfaceOfRevolution"/> lie at u from -2π to 0, because
    /// <see cref="Make3D.Rotate"/> reverses them, and reversing maps u to -u. The surface kept the used area it had before the
    /// reversal (0 to 2π), and a clone, as the boolean operation makes of both shells, lost it altogether, so the intersections
    /// that are computed on the <see cref="ISurfaceImpl.BoxedSurfaceEx"/> of the used area or the natural bounds (0 to 2π) found
    /// nothing on these faces. As the second operand of a difference, or in a union, the solid is reversed once more, back to
    /// 0 to 2π, which is why those operations were right.
    /// </para>
    /// </summary>
    [TestClass]
    public class RevolvedBSplineBooleanTests
    {
        private const int TimeoutMilliseconds = 120000;

        private static BSpline Profile()
        {
            BSpline bsp = BSpline.Construct();
            bsp.ThroughPoints(new[] { new GeoPoint(10, 0, 0), new GeoPoint(12, 0, 3), new GeoPoint(11, 0, 6), new GeoPoint(10, 0, 9) }, 3, false);
            return bsp;
        }

        /// <summary>
        /// The profile Line, BSpline, Line, Line in the xz plane, rotated a full circle about the z axis.
        /// </summary>
        private static Solid RevolvedBSplineProfile()
        {
            GeoObject.Path path = GeoObject.Path.Construct();
            path.Set(new ICurve[] { Line.TwoPoints(new GeoPoint(0, 0, 0), new GeoPoint(10, 0, 0)), Profile(),
                Line.TwoPoints(new GeoPoint(10, 0, 9), new GeoPoint(0, 0, 9)), Line.TwoPoints(new GeoPoint(0, 0, 9), new GeoPoint(0, 0, 0)) });
            Face face = Face.MakeFace(new GeoObjectList(path));
            Solid res = Make3D.Rotate(face, new Axis(GeoPoint.Origin, GeoVector.ZAxis), SweepAngle.Full, 0.0, null) as Solid;
            Assert.IsNotNull(res, "the rotation makes a solid");
            Assert.IsTrue(res.Shells[0].Faces.Any(f => f.Surface is SurfaceOfRevolution), "the BSpline makes a SurfaceOfRevolution");
            return res;
        }

        /// <summary>
        /// The radius of the solid at height <paramref name="z"/> (0 &lt;= z &lt;= 9), z rises monotonically along the BSpline.
        /// </summary>
        private static double Radius(ICurve profile, double z)
        {
            double lo = 0.0, hi = 1.0;
            bool rising = profile.EndPoint.z > profile.StartPoint.z;
            for (int i = 0; i < 60; i++)
            {
                double m = (lo + hi) / 2.0;
                if ((profile.PointAt(m).z < z) == rising) lo = m; else hi = m;
            }
            return profile.PointAt((lo + hi) / 2.0).x;
        }

        /// <summary>
        /// The area of the disk with radius <paramref name="r"/> about the origin within the rectangle [x0,x1]×[y0,y1].
        /// </summary>
        private static double DiskInRectangle(double r, double x0, double x1, double y0, double y1)
        {
            double a = Math.Max(-r, x0), b = Math.Min(r, x1);
            if (a >= b) return 0.0;
            // x = r sin(t), the chord at x has the half length r cos(t)
            double t0 = Math.Asin(a / r), t1 = Math.Asin(b / r);
            return Simpson(t => { double s = r * Math.Cos(t); return Math.Max(0.0, Math.Min(s, y1) - Math.Max(-s, y0)) * s; }, t0, t1, 4000);
        }

        private static double Simpson(Func<double, double> f, double a, double b, int n)
        {
            double h = (b - a) / n, sum = f(a) + f(b);
            for (int i = 1; i < n; i++) sum += f(a + i * h) * (i % 2 == 1 ? 4 : 2);
            return sum * h / 3.0;
        }

        /// <summary>
        /// The volume of the revolved solid within the box [min, max].
        /// </summary>
        private static double ExactIntersection(GeoPoint min, GeoPoint max)
        {
            ICurve profile = Profile();
            double z0 = Math.Max(0.0, min.z), z1 = Math.Min(9.0, max.z);
            if (z0 >= z1) return 0.0;
            return Simpson(z => DiskInRectangle(Radius(profile, z), min.x, max.x, min.y, max.y), z0, z1, 400);
        }

        private static double ExactSolidVolume() => ExactIntersection(new GeoPoint(-20, -20, -1), new GeoPoint(20, 20, 10));

        private static Solid Box(GeoPoint min, GeoPoint max) => Make3D.MakeBox(min, (max.x - min.x) * GeoVector.XAxis, (max.y - min.y) * GeoVector.YAxis, (max.z - min.z) * GeoVector.ZAxis);

        private static double Volume(Solid[] solids) => solids.Sum(s => s.Volume(1e-4));

        private static Solid[] WithTimeout(Func<Solid[]> operation)
        {
            Task<Solid[]> task = Task.Run(operation);
            Assert.IsTrue(task.Wait(TimeoutMilliseconds), "the boolean operation did not return in time");
            return task.Result ?? new Solid[0];
        }

        private static void AssertClosed(Solid[] solids)
        {
            foreach (Solid s in solids)
                foreach (Shell sh in s.Shells)
                    Assert.AreEqual(0, sh.OpenEdges.Length, "the result has open edges");
        }

        private static void AssertVolume(double expected, Solid[] result, string what)
        {
            Assert.IsTrue(result.Length > 0, what + ": no result");
            AssertClosed(result);
            double actual = Volume(result);
            Assert.AreEqual(expected, actual, 1e-3 * expected, what);
        }

        [TestMethod]
        public void ReversingTheSurfaceMovesItsUsedAreaWithTheFace()
        {
            foreach (Face face in RevolvedBSplineProfile().Shells[0].Faces.Where(f => f.Surface is SurfaceOfRevolution))
            {
                AssertUsedAreaContainsTheDomain(face);
                face.ReverseOrientation();
                AssertUsedAreaContainsTheDomain(face);
                Face clone = face.Clone() as Face;
                AssertUsedAreaContainsTheDomain(clone);
            }
        }

        private static void AssertUsedAreaContainsTheDomain(Face face)
        {
            BoundingRect usedArea = (face.Surface as ISurfaceImpl).usedArea;
            BoundingRect domain = face.Domain;
            Assert.IsFalse(usedArea.IsEmpty(), "the surface has a used area");
            Assert.IsTrue(usedArea.Left <= domain.Left + 1e-6 && usedArea.Right >= domain.Right - 1e-6, $"the used area {usedArea.Left}..{usedArea.Right} contains the domain {domain.Left}..{domain.Right} in u");
        }

        /// <summary>
        /// The solid read from a JSON file, whose surfaces get their used area from the faces when these are read.
        /// </summary>
        [TestMethod]
        public void SubtractABoxFromTheSolidReadFromJson()
        {
            Project project = Project.CreateSimpleProject();
            project.GetActiveModel().Add(RevolvedBSplineProfile());
            MemoryStream written = new MemoryStream();
            project.WriteToJson(written);
            Solid read = Project.ReadFromJson(new MemoryStream(written.ToArray())).GetActiveModel().AllObjects.OfType<Solid>().Single();
            GeoPoint min = new GeoPoint(-20, -20, 5), max = new GeoPoint(20, 20, 15);
            AssertVolume(ExactSolidVolume() - ExactIntersection(min, max), WithTimeout(() => Solid.Subtract(read, Box(min, max))), "read solid - box");
            AssertVolume(ExactIntersection(min, max), WithTimeout(() => Solid.Intersect(read, Box(min, max))), "read solid ∩ box");
        }

        [TestMethod]
        public void TheExactVolumeOfTheSolidMatches()
        {
            Assert.AreEqual(ExactSolidVolume(), RevolvedBSplineProfile().Volume(1e-4), 1e-4 * ExactSolidVolume());
        }

        public static IEnumerable<object[]> Boxes => new[]
        {
            new object[] { "above z = 5", new GeoPoint(-20, -20, 5), new GeoPoint(20, 20, 15) },
            new object[] { "quadrant", new GeoPoint(0, 0, -5), new GeoPoint(20, 20, 15) },
            new object[] { "notch", new GeoPoint(0, 0, 4), new GeoPoint(20, 20, 15) },
            new object[] { "from the side", new GeoPoint(8, -20, -5), new GeoPoint(20, 20, 15) },
            new object[] { "side slot", new GeoPoint(9, -3, 2), new GeoPoint(20, 3, 7) },
            new object[] { "from the top", new GeoPoint(-5, -5, 6), new GeoPoint(5, 5, 15) },
            new object[] { "closed loop inside the face", new GeoPoint(11.5, -20, -5), new GeoPoint(20, 20, 15) },
        };

        [TestMethod]
        [DynamicData(nameof(Boxes))]
        public void SubtractABox(string name, GeoPoint min, GeoPoint max)
        {
            double expected = ExactSolidVolume() - ExactIntersection(min, max);
            AssertVolume(expected, WithTimeout(() => Solid.Subtract(RevolvedBSplineProfile(), Box(min, max))), "solid - box, " + name);
        }

        [TestMethod]
        [DynamicData(nameof(Boxes))]
        public void IntersectWithABox(string name, GeoPoint min, GeoPoint max)
        {
            double expected = ExactIntersection(min, max);
            AssertVolume(expected, WithTimeout(() => Solid.Intersect(RevolvedBSplineProfile(), Box(min, max))), "solid ∩ box, " + name);
        }

        [TestMethod]
        [DynamicData(nameof(Boxes))]
        public void SubtractTheSolidFromABox(string name, GeoPoint min, GeoPoint max)
        {
            double boxVolume = (max.x - min.x) * (max.y - min.y) * (max.z - min.z);
            double expected = boxVolume - ExactIntersection(min, max);
            AssertVolume(expected, WithTimeout(() => Solid.Subtract(Box(min, max), RevolvedBSplineProfile())), "box - solid, " + name);
        }

        [TestMethod]
        [DynamicData(nameof(Boxes))]
        public void UniteWithABox(string name, GeoPoint min, GeoPoint max)
        {
            double boxVolume = (max.x - min.x) * (max.y - min.y) * (max.z - min.z);
            double expected = ExactSolidVolume() + boxVolume - ExactIntersection(min, max);
            Solid united = WithTimeout(() => { Solid u = Solid.Unite(RevolvedBSplineProfile(), Box(min, max)); return u == null ? null : new[] { u }; }).FirstOrDefault();
            Assert.IsNotNull(united, "solid ∪ box, " + name + ": no result");
            AssertVolume(expected, new[] { united }, "solid ∪ box, " + name);
        }
    }
}
