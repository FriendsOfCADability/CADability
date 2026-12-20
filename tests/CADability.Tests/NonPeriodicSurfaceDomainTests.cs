using CADability.Curve2D;
using CADability.GeoObject;
using CADability.Shapes;

namespace CADability.Tests
{
    /// <summary>
    /// The domain of a <see cref="NonPeriodicSurface"/> (<see cref="IRestrictedDomain"/>) and what
    /// <see cref="Face.GetTriangulation"/> and <see cref="Face.GetSimpleTriangulation"/> make of faces on surfaces with such a
    /// domain. <see cref="Face.GetTriangulation"/> replaces the points whose u/v the surface reports as outside its domain by
    /// <see cref="IRestrictedDomain.RestrictedPointAt"/>, <see cref="Face.GetSimpleTriangulation"/> does not. For a
    /// <see cref="NonPeriodicSurface"/> with a pole (the unit disc with the pole in its center) the inside and the outside were
    /// exchanged, so that correction moved all the inner points of a face to the rim of the disc.
    /// </summary>
    [TestClass]
    public class NonPeriodicSurfaceDomainTests
    {
        private static readonly ConicalSurface cone = new ConicalSurface(GeoPoint.Origin, GeoVector.XAxis, GeoVector.YAxis, GeoVector.ZAxis, Math.PI / 6);
        private static readonly SphericalSurface sphere = new SphericalSurface(GeoPoint.Origin, 5 * GeoVector.XAxis, 5 * GeoVector.YAxis, 5 * GeoVector.ZAxis);
        private static readonly ToroidalSurface torus = new ToroidalSurface(GeoPoint.Origin, GeoVector.XAxis, GeoVector.YAxis, GeoVector.ZAxis, 10, 3);

        /// <summary>The cone from its apex (the pole, at the origin of the u/v system) to v = 10 (the unit circle).</summary>
        private static NonPeriodicSurface ConeWithPole() => new NonPeriodicSurface(cone, new BoundingRect(0, 0, 2 * Math.PI, 10));
        /// <summary>The lower half of the sphere, the south pole at the origin of the u/v system, the equator on the unit circle.</summary>
        private static NonPeriodicSurface HemisphereWithPole() => new NonPeriodicSurface(sphere, new BoundingRect(0, -Math.PI / 2, 2 * Math.PI, 0));
        /// <summary>A band around the torus, a ring from 0.5 to 1.5 in the u/v system.</summary>
        private static NonPeriodicSurface TorusBand() => new NonPeriodicSurface(torus, new BoundingRect(0, 0.5, 2 * Math.PI, 2.5));

        private static double Area(GeoPoint[] p, int[] tri)
        {
            double sum = 0.0;
            for (int i = 0; i < tri.Length; i += 3) sum += 0.5 * ((p[tri[i + 1]] - p[tri[i]]) ^ (p[tri[i + 2]] - p[tri[i]])).Length;
            return sum;
        }

        private static Face Disc(ISurface surface, GeoPoint2D center, double radius) => Face.MakeFace(surface, new SimpleShape(Border.MakeCircle(center, radius)));
        private static Face Ring(ISurface surface, double outer, double inner) => Face.MakeFace(surface, new SimpleShape(Border.MakeCircle(GeoPoint2D.Origin, outer), Border.MakeCircle(GeoPoint2D.Origin, inner)));

        /// <summary>
        /// The domain of a surface with a pole is the unit disc, as <see cref="IRestrictedDomain.Clip"/> has it:
        /// <see cref="IRestrictedDomain.IsInside"/> said the opposite, and <see cref="IRestrictedDomain.RestrictedPointAt"/>
        /// moved the points of the disc to its rim.
        /// </summary>
        [TestMethod]
        [DataRow(0.0, 0.0, true)]
        [DataRow(0.3, 0.2, true)]
        [DataRow(-0.6, 0.7, true)]
        [DataRow(0.0, -0.99, true)]
        [DataRow(0.8, 0.8, false)]
        [DataRow(-1.2, 0.1, false)]
        public void DomainOfASurfaceWithAPoleIsTheUnitDisc(double u, double v, bool inside)
        {
            foreach (NonPeriodicSurface surface in new[] { ConeWithPole(), HemisphereWithPole() })
            {
                IRestrictedDomain domain = surface;
                GeoPoint2D uv = new GeoPoint2D(u, v);
                Assert.AreEqual(inside, domain.IsInside(uv), $"IsInside({u}, {v})");
                // Clip agrees: a short line through the point is inside or not
                double[] clipped = domain.Clip(new Line2D(new GeoPoint2D(u - 1e-3, v), new GeoPoint2D(u + 1e-3, v)));
                Assert.AreEqual(inside, clipped.Length > 0, $"Clip at ({u}, {v})");
                GeoPoint restricted = domain.RestrictedPointAt(uv);
                if (inside)
                {
                    Assert.IsTrue((restricted | surface.PointAt(uv)) < 1e-12, $"RestrictedPointAt({u}, {v}) is not the point of the surface");
                }
                else
                {   // the closest point of the domain: on the unit circle, in the same direction
                    double l = Math.Sqrt(u * u + v * v);
                    Assert.IsTrue((restricted | surface.PointAt(new GeoPoint2D(u / l, v / l))) < 1e-12, $"RestrictedPointAt({u}, {v}) is not on the rim of the domain");
                }
            }
        }

        /// <summary>
        /// Faces on a surface with a pole: every point of the triangulation is the point of the surface at its u/v, and the
        /// triangles have the area of the face. The inner points were all moved to the rim of the domain: the cone had 97
        /// instead of 157 square units, the hemisphere 88 instead of 157, a small disc beside the pole 0.05 instead of 14.1.
        /// </summary>
        [TestMethod]
        [DataRow("cone", 0.0, 1.0, 0.01)]
        [DataRow("cone", 0.0, 1.0, 0.1)]
        [DataRow("cone", 0.0, 0.8, 0.01)]
        [DataRow("cone", 0.5, 0.3, 0.01)]
        [DataRow("hemisphere", 0.0, 1.0, 0.01)]
        [DataRow("hemisphere", 0.5, 0.3, 0.01)]
        public void TriangulationOfAFaceOnASurfaceWithAPole(string which, double center, double radius, double precision)
        {
            NonPeriodicSurface surface = which == "cone" ? ConeWithPole() : HemisphereWithPole();
            Face face = Disc(surface, new GeoPoint2D(center, 0.0), radius);
            face.GetTriangulation(precision, out GeoPoint[] points, out GeoPoint2D[] uv, out int[] index, out BoundingBox _);
            Assert.IsTrue(index.Length >= 3, "no triangles");
            for (int i = 0; i < points.Length; ++i)
            {
                Assert.IsTrue((points[i] | surface.PointAt(uv[i])) < 1e-9, $"point {i} at ({uv[i].x}, {uv[i].y}) is {points[i] | surface.PointAt(uv[i])} away from the point of the surface at its u/v");
            }
            double area = Area(points, index);
            if (center == 0.0)
            {   // the part of the surface around the pole up to the circle, which is a circle in 3d as well
                GeoPoint rim = surface.PointAt(new GeoPoint2D(radius, 0.0));
                double r = Math.Sqrt(rim.x * rim.x + rim.y * rim.y);
                double exact = which == "cone" ? Math.PI * r * (rim | GeoPoint.Origin) : 2.0 * Math.PI * 5.0 * (5.0 - Math.Abs(rim.z));
                Assert.AreEqual(exact, area, (precision > 0.05 ? 0.03 : 0.01) * exact, "the area of the triangles");
            }
            // GetSimpleTriangulation, which does not ask the surface for its domain, has the same area
            face.GetSimpleTriangulation(precision, false, out GeoPoint[] simplePoints, out GeoPoint2D[] simpleUv, out int[] simpleIndex, out int[] _);
            Assert.AreEqual(Area(simplePoints, simpleIndex), area, 0.01 * area, "the area of GetTriangulation and of GetSimpleTriangulation");
        }

        /// <summary>
        /// A line through the inside of the domain of a surface with a pole intersects the surface: the patches whose corners
        /// were all "outside" (that is inside) were left out of the hull that finds the intersections.
        /// </summary>
        [TestMethod]
        public void LineIntersectionWithASurfaceWithAPole()
        {
            NonPeriodicSurface surface = ConeWithPole();
            GeoPoint2D uv = new GeoPoint2D(0.21, -0.33);
            GeoPoint onSurface = surface.PointAt(uv);
            GeoVector direction = new GeoVector(onSurface.x, onSurface.y, 0.0); // radial, crosses the cone here and on the other side
            GeoPoint2D[] found = surface.GetLineIntersection(onSurface - direction, direction);
            Assert.IsTrue(found.Any(f => (surface.PointAt(f) | onSurface) < 1e-6), $"{found.Length} intersections, none at the expected point");
        }

        /// <summary>
        /// What <see cref="Face.GetSimpleTriangulation"/> returns for faces on surfaces with a restricted domain, although it
        /// does not use <see cref="IRestrictedDomain"/>: the points are on the surface at their u/v, also those of the
        /// boundary polygons on the rim of the domain, and the area is the one of <see cref="Face.GetTriangulation"/>. The
        /// surfaces continue beyond their domain (<see cref="NonPeriodicSurface"/>) or restrict the point themselves
        /// (<see cref="CylindricalSurfaceNP"/>).
        /// </summary>
        [TestMethod]
        [DataRow("torus", 1.5, 0.5)]
        [DataRow("torus", 1.3, 0.7)]
        [DataRow("cylinder", 5.0, 2.5)]
        [DataRow("cylinder", 4.5, 3.0)]
        [DataRow("cone", 1.0, 0.0)]
        public void SimpleTriangulationOnSurfacesWithARestrictedDomain(string which, double outer, double inner)
        {
            ISurface surface, geometry;
            switch (which)
            {
                case "torus": surface = TorusBand(); geometry = torus; break;
                case "cylinder":
                    surface = new CylindricalSurfaceNP(GeoPoint.Origin, 5 * GeoVector.XAxis, 5 * GeoVector.YAxis, 10 * GeoVector.ZAxis);
                    geometry = new CylindricalSurface(GeoPoint.Origin, 5 * GeoVector.XAxis, 5 * GeoVector.YAxis, GeoVector.ZAxis);
                    break;
                default: surface = ConeWithPole(); geometry = cone; break;
            }
            IRestrictedDomain domain = (IRestrictedDomain)surface;
            Face face = inner > 0.0 ? Ring(surface, outer, inner) : Disc(surface, GeoPoint2D.Origin, outer);
            const double precision = 0.01;
            face.GetTriangulation(precision, out GeoPoint[] points, out GeoPoint2D[] uv, out int[] index, out BoundingBox _);
            foreach (bool noInnerPoints in new[] { false, true })
            {
                face.GetSimpleTriangulation(precision, noInnerPoints, out GeoPoint[] simplePoints, out GeoPoint2D[] simpleUv, out int[] simpleIndex, out int[] loops);
                Assert.AreEqual(inner > 0.0 ? 2 : 1, loops.Length, "one loop for the outline and one for the hole");
                Assert.IsTrue(simpleIndex.Length >= 3, "no triangles");
                for (int i = 0; i < simplePoints.Length; ++i)
                {
                    Assert.IsTrue((simplePoints[i] | surface.PointAt(simpleUv[i])) < 1e-9, $"point {i} is not the point of the surface at its u/v");
                    Assert.IsTrue((simplePoints[i] | domain.RestrictedPointAt(simpleUv[i])) < 1e-9, $"point {i} is not in the domain of the surface");
                    Assert.IsTrue((simplePoints[i] | geometry.PointAt(geometry.PositionOf(simplePoints[i]))) < 1e-9, $"point {i} is not on the surface");
                }
                if (!noInnerPoints) Assert.AreEqual(Area(points, index), Area(simplePoints, simpleIndex), 0.01 * Area(points, index), "the area of GetTriangulation and of GetSimpleTriangulation");
            }
        }
    }
}
