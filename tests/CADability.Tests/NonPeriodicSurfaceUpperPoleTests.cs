using CADability.Curve2D;
using CADability.GeoObject;
using CADability.Shapes;

namespace CADability.Tests
{
    /// <summary>
    /// A <see cref="NonPeriodicSurface"/> of a periodic surface with a pole maps the pole to the center of the unit disc. When the
    /// pole was at the upper end of the bounds of the periodic surface (the north pole of a sphere, the apex of a NURBS cone at
    /// the end of its v range), the pole was on the unit circle instead and the other end of the bounds in the center: a whole
    /// circle of the surface at a single point of the u/v system, and no face around the pole could be made. Surfaces read from
    /// files which were written that way keep their system, because the 2d curves of their faces are stored in it.
    /// </summary>
    [TestClass]
    public class NonPeriodicSurfaceUpperPoleTests
    {
        private static readonly SphericalSurface sphere = new SphericalSurface(GeoPoint.Origin, 5 * GeoVector.XAxis, 5 * GeoVector.YAxis, 5 * GeoVector.ZAxis);

        /// <summary>
        /// The cone of radius 5 at z = 0 with its apex at (0, 0, 10) as a NURBS surface, the apex at the end of the parameter
        /// which is not periodic: periodic in u with the pole at the upper v (<paramref name="vPeriodic"/> false) or the
        /// same with u and v exchanged.
        /// </summary>
        private static NurbsSurface NurbsCone(bool vPeriodic)
        {
            double w = Math.Sqrt(0.5);
            double[] cx = { 1, 1, 0, -1, -1, -1, 0, 1, 1 };
            double[] cy = { 0, 1, 1, 1, 0, -1, -1, -1, 0 };
            double[] wc = { 1, w, 1, w, 1, w, 1, w, 1 };
            double[] r = { 5, 0 };
            double[] z = { 0, 10 };
            GeoPoint[,] poles = vPeriodic ? new GeoPoint[2, 9] : new GeoPoint[9, 2];
            double[,] weights = vPeriodic ? new double[2, 9] : new double[9, 2];
            for (int i = 0; i < 9; i++)
            {
                for (int j = 0; j < 2; j++)
                {
                    GeoPoint p = new GeoPoint(cx[i] * r[j], cy[i] * r[j], z[j]);
                    if (vPeriodic) { poles[j, i] = p; weights[j, i] = wc[i]; }
                    else { poles[i, j] = p; weights[i, j] = wc[i]; }
                }
            }
            double[] around = { 0, 1, 2, 3, 4 }, along = { 0, 1 };
            int[] aroundMults = { 3, 2, 2, 2, 3 }, alongMults = { 2, 2 };
            if (vPeriodic) return new NurbsSurface(poles, weights, along, around, alongMults, aroundMults, 1, 2, false, true);
            return new NurbsSurface(poles, weights, around, along, aroundMults, alongMults, 2, 1, true, false);
        }

        private static ISurface Periodic(string which)
        {
            switch (which)
            {
                case "sphere": return sphere;
                case "nurbs u": return NurbsCone(false);
                default: return NurbsCone(true);
            }
        }
        /// <summary>The pole at the upper end of the bounds: the upper half of the sphere, the whole NURBS cone</summary>
        private static NonPeriodicSurface UpperPole(string which, out ISurface periodic, out GeoPoint pole)
        {
            periodic = Periodic(which);
            if (which == "sphere")
            {
                pole = new GeoPoint(0, 0, 5);
                return new NonPeriodicSurface(periodic, new BoundingRect(0, 0, 2 * Math.PI, Math.PI / 2));
            }
            pole = new GeoPoint(0, 0, 10);
            periodic.GetNaturalBounds(out double umin, out double umax, out double vmin, out double vmax);
            return new NonPeriodicSurface(periodic, new BoundingRect(umin, vmin, umax, vmax));
        }

        private static double Area(GeoPoint[] p, int[] tri)
        {
            double sum = 0.0;
            for (int i = 0; i < tri.Length; i += 3) sum += 0.5 * ((p[tri[i + 1]] - p[tri[i]]) ^ (p[tri[i + 2]] - p[tri[i]])).Length;
            return sum;
        }

        /// <summary>The test surfaces are what they are meant to be: periodic in one direction, a single pole at the upper end of the other</summary>
        [TestMethod]
        [DataRow("sphere")]
        [DataRow("nurbs u")]
        [DataRow("nurbs v")]
        public void TheTestSurfacesHaveTheirPoleAtTheUpperEnd(string which)
        {
            ISurface periodic = Periodic(which);
            periodic.GetNaturalBounds(out double umin, out double umax, out double vmin, out double vmax);
            if (which == "nurbs v")
            {
                Assert.IsTrue(periodic.IsVPeriodic && !periodic.IsUPeriodic, "periodic in v only");
                CollectionAssert.AreEqual(new[] { umax }, periodic.GetUSingularities(), "one pole at the upper u");
            }
            else
            {
                Assert.IsTrue(periodic.IsUPeriodic && (which == "sphere" || !periodic.IsVPeriodic), "periodic in u");
                CollectionAssert.Contains(periodic.GetVSingularities(), which == "sphere" ? Math.PI / 2 : vmax, "a pole at the upper v");
            }
        }

        /// <summary>
        /// The pole is in the center of the unit disc and the other end of the bounds on the unit circle, the system has the
        /// orientation of the periodic surface, and <see cref="NonPeriodicSurface.PositionOf"/> is the inverse of
        /// <see cref="NonPeriodicSurface.PointAt"/>.
        /// </summary>
        [TestMethod]
        [DataRow("sphere")]
        [DataRow("nurbs u")]
        [DataRow("nurbs v")]
        public void ThePoleAtTheUpperEndIsInTheCenter(string which)
        {
            NonPeriodicSurface surface = UpperPole(which, out ISurface periodic, out GeoPoint pole);
            Assert.IsTrue((surface.PointAt(GeoPoint2D.Origin) | pole) < 1e-9, $"the center is {surface.PointAt(GeoPoint2D.Origin)}, not the pole");
            for (int i = 0; i < 12; ++i)
            {
                double a = i * Math.PI / 6 + 0.1;
                GeoPoint rim = surface.PointAt(new GeoPoint2D(Math.Cos(a), Math.Sin(a)));
                Assert.AreEqual(0.0, rim.z, 1e-9, "the unit circle is the other end of the bounds, the circle at z = 0");
                Assert.AreEqual(5.0, Math.Sqrt(rim.x * rim.x + rim.y * rim.y), 0.01, "the unit circle is the other end of the bounds, radius 5");
                GeoPoint close = surface.PointAt(new GeoPoint2D(1e-3 * Math.Cos(a), 1e-3 * Math.Sin(a)));
                Assert.IsTrue((close | pole) < 0.05, "a point close to the center is close to the pole");
                foreach (double l in new[] { 0.2, 0.5, 0.9 })
                {
                    GeoPoint2D uv = new GeoPoint2D(l * Math.Cos(a), l * Math.Sin(a));
                    GeoPoint p = surface.PointAt(uv);
                    Assert.IsTrue((surface.PositionOf(p) | uv) < 1e-6, $"PositionOf(PointAt({uv})) is {surface.PositionOf(p)}");
                    GeoVector n = surface.GetNormal(uv).Normalized;
                    GeoVector np = periodic.GetNormal(periodic.PositionOf(p)).Normalized;
                    Assert.IsTrue(n * np > 0.99, $"the normal at {uv} is {n}, the periodic surface has {np}");
                }
            }
        }

        /// <summary>
        /// A face around the pole, bounded by a circle around the center of the u/v system, has edges and its triangles have
        /// the area of that part of the surface. Without the pole in the center the face had no triangles at all.
        /// </summary>
        [TestMethod]
        [DataRow("sphere", 1.0)]
        [DataRow("sphere", 0.5)]
        [DataRow("nurbs u", 1.0)]
        [DataRow("nurbs u", 0.5)]
        [DataRow("nurbs v", 1.0)]
        [DataRow("nurbs v", 0.5)]
        public void AFaceAroundThePoleAtTheUpperEnd(string which, double radius)
        {
            NonPeriodicSurface surface = UpperPole(which, out ISurface _, out GeoPoint pole);
            Face face = Face.MakeFace(surface, new SimpleShape(Border.MakeCircle(GeoPoint2D.Origin, radius)));
            GeoPoint rim = surface.PointAt(new GeoPoint2D(radius, 0.0));
            double r = Math.Sqrt(rim.x * rim.x + rim.y * rim.y);
            // the cap of the sphere or the cone from its apex to the circle through rim
            double exact = which == "sphere" ? 2.0 * Math.PI * 5.0 * (5.0 - rim.z) : Math.PI * r * (rim | pole);
            Assert.IsTrue(exact > 10.0, "the circle in u/v is a circle around the pole");
            foreach (Edge edge in face.OutlineEdges)
            {
                Assert.AreEqual(rim.z, edge.Curve3D.PointAt(0.3).z, 1e-6, "the outline is the circle around the axis");
            }
            face.GetTriangulation(0.01, out GeoPoint[] points, out GeoPoint2D[] uv, out int[] index, out BoundingBox _);
            Assert.IsTrue(index.Length >= 3, "no triangles");
            Assert.AreEqual(exact, Area(points, index), 0.02 * exact, "the area of the triangles");
            face.GetSimpleTriangulation(0.01, false, out GeoPoint[] simplePoints, out GeoPoint2D[] _, out int[] simpleIndex, out int[] _);
            Assert.AreEqual(exact, Area(simplePoints, simpleIndex), 0.02 * exact, "the area of the simple triangulation");
        }

        /// <summary>
        /// What <see cref="NurbsSurface.GetNonPeriodicSurface"/> makes for curves below the pole, as the STEP import does with
        /// "StepImport.PreferNonPeriodic": the bounds are extended to the pole, which is then at their upper end. The circle
        /// the bounds start with was a single point of the u/v system.
        /// </summary>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void NonPeriodicSurfaceOfANurbsSurfaceForCurvesBelowThePole(bool vPeriodic)
        {
            NurbsSurface cone = NurbsCone(vPeriodic);
            cone.GetNaturalBounds(out double umin, out double umax, out double vmin, out double vmax);
            // the circle at half the height of the cone
            ICurve circle = vPeriodic ? cone.FixedU((umin + umax) / 2, vmin, vmax) : cone.FixedV((vmin + vmax) / 2, umin, umax);
            NonPeriodicSurface surface = cone.GetNonPeriodicSurface(new[] { circle }) as NonPeriodicSurface;
            Assert.IsNotNull(surface);
            Assert.IsTrue((surface.PointAt(GeoPoint2D.Origin) | new GeoPoint(0, 0, 10)) < 1e-9, "the apex is in the center");
            double length = 0.0;
            GeoPoint2D last = surface.PositionOf(circle.PointAt(0.0));
            for (int i = 1; i <= 100; ++i)
            {
                GeoPoint2D uv = surface.PositionOf(circle.PointAt(i / 100.0));
                Assert.AreEqual(1.0, Math.Sqrt(uv.x * uv.x + uv.y * uv.y), 1e-3, "the circle is the unit circle"); // the bounds of a single circle are widened a little
                length += uv | last;
                last = uv;
            }
            Assert.AreEqual(2.0 * Math.PI, length, 0.01, "once around the unit circle");
        }

        /// <summary>
        /// The files: a surface with the pole in the center says so ("PoleAtCenter") and is read the same. A file without it was
        /// written with the pole on the unit circle and the surface keeps that system, also when it is cloned or modified,
        /// so that the 2d curves of its faces stay valid. Surfaces with the pole at the lower end are written as before.
        /// </summary>
        [TestMethod]
        [DataRow("sphere")]
        [DataRow("nurbs u")]
        [DataRow("nurbs v")]
        public void FilesKeepTheirParametricSystem(string which)
        {
            NonPeriodicSurface surface = UpperPole(which, out ISurface _, out GeoPoint pole);
            string json = JsonSerialize.ToString(surface);
            StringAssert.Contains(json, "\"PoleAtCenter\":true");
            NonPeriodicSurface read = JsonSerialize.FromString(json) as NonPeriodicSurface;
            Assert.IsNotNull(read);
            GeoPoint2D[] samples = { GeoPoint2D.Origin, new GeoPoint2D(0.3, 0.4), new GeoPoint2D(-0.6, 0.2), new GeoPoint2D(0.1, -0.9) };
            foreach (GeoPoint2D uv in samples) Assert.IsTrue((surface.PointAt(uv) | read.PointAt(uv)) < 1e-9, $"read back: a different point at {uv}");
            Assert.AreEqual(json, JsonSerialize.ToString(read), "written again");

            // a file of an earlier version
            string oldJson = json.Replace(",\"PoleAtCenter\":true", "");
            Assert.AreNotEqual(json, oldJson);
            NonPeriodicSurface old = JsonSerialize.FromString(oldJson) as NonPeriodicSurface;
            Assert.IsNotNull(old);
            Assert.AreEqual(0.0, old.PointAt(GeoPoint2D.Origin).z, 1e-9, "the older system has the lower end of the bounds in the center");
            Assert.IsTrue((old.PointAt(new GeoPoint2D(0.6, 0.8)) | pole) < 1e-9, "the older system has the pole on the unit circle");
            Assert.AreEqual(oldJson, JsonSerialize.ToString(old), "written again, it is still a file of the older system");
            ISurface clone = old.Clone();
            ISurface moved = old.GetModified(ModOp.Translate(1, 2, 3));
            ISurface copied = surface.Clone();
            copied.CopyData(old);
            foreach (GeoPoint2D uv in samples.Skip(1))
            {
                GeoPoint p = old.PointAt(uv);
                Assert.IsTrue((old.PositionOf(p) | uv) < 1e-6, $"PositionOf in the older system at {uv}");
                Assert.IsTrue((clone.PointAt(uv) | p) < 1e-9, $"the clone has a different point at {uv}");
                Assert.IsTrue((copied.PointAt(uv) | p) < 1e-9, $"CopyData made a different point at {uv}");
                Assert.IsTrue((moved.PointAt(uv) | (p + new GeoVector(1, 2, 3))) < 1e-9, $"the moved surface has a different point at {uv}");
            }
        }

        /// <summary>A surface with the pole at the lower end of the bounds is written as it always was</summary>
        [TestMethod]
        public void TheFileOfASurfaceWithThePoleAtTheLowerEndIsUnchanged()
        {
            NonPeriodicSurface surface = new NonPeriodicSurface(sphere, new BoundingRect(0, -Math.PI / 2, 2 * Math.PI, 0));
            string json = JsonSerialize.ToString(surface);
            Assert.IsFalse(json.Contains("PoleAtCenter"));
            NonPeriodicSurface read = JsonSerialize.FromString(json) as NonPeriodicSurface;
            Assert.IsTrue((read.PointAt(GeoPoint2D.Origin) | new GeoPoint(0, 0, -5)) < 1e-9, "the south pole is in the center");
            Assert.IsTrue((read.PointAt(new GeoPoint2D(0.3, 0.4)) | surface.PointAt(new GeoPoint2D(0.3, 0.4))) < 1e-9);
        }

        /// <summary>
        /// <see cref="Face.GetTriangulation"/> of a face whose boundary polygons intersect each other: a ring on a torus so thin,
        /// that the chords of the inner circle cross the outer polygon (16 and 144 such points in these cases). The crossings are outside of the domain of the surface
        /// (inside the inner circle of the ring 0.5 to 1.5), and such points are replaced by
        /// <see cref="IRestrictedDomain.RestrictedPointAt"/>, as for faces with polygons which do not intersect. For this case
        /// the replacement was made in an array which had been copied before and so was lost.
        /// </summary>
        [TestMethod]
        [DataRow(0.5005, 1.0)]
        [DataRow(0.505, 1.0)]
        [DataRow(0.50005, 0.01)]
        public void PointsOutsideOfTheDomainAreRestrictedWhenThePolygonsIntersect(double outer, double precision)
        {
            ToroidalSurface torus = new ToroidalSurface(GeoPoint.Origin, GeoVector.XAxis, GeoVector.YAxis, GeoVector.ZAxis, 10, 3);
            NonPeriodicSurface surface = new NonPeriodicSurface(torus, new BoundingRect(0, 0.5, 2 * Math.PI, 2.5));
            IRestrictedDomain domain = surface;
            Face face = Face.MakeFace(surface, new SimpleShape(Border.MakeCircle(GeoPoint2D.Origin, outer), Border.MakeCircle(GeoPoint2D.Origin, 0.5)));
            face.GetTriangulation(precision, out GeoPoint[] points, out GeoPoint2D[] uv, out int[] index, out BoundingBox _);
            Assert.IsTrue(index.Length >= 3, "no triangles");
            int outside = 0;
            for (int i = 0; i < points.Length; ++i)
            {
                // by more than rounding: the points of the polygons are on the rim of the domain
                if (Math.Sqrt(uv[i].x * uv[i].x + uv[i].y * uv[i].y) < 0.5 - 1e-9) ++outside;
                Assert.IsTrue((points[i] | domain.RestrictedPointAt(uv[i])) < 1e-9, $"point {i} at ({uv[i].x}, {uv[i].y}) is {points[i] | domain.RestrictedPointAt(uv[i])} away from the domain of the surface");
            }
            Assert.IsTrue(outside > 0, "the test needs points outside of the domain, that is intersecting polygons");
        }
    }
}
