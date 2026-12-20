using CADability.Curve2D;
using CADability.GeoObject;
using CADability.Shapes;

namespace CADability.Tests
{
    /// <summary>
    /// <see cref="Face.GetSimpleTriangulation"/> for faces whose boundary polygons intersect each other or themselves: two
    /// curves that touch or come close are approximated with different points, and the polygons cross although the curves do
    /// not. <see cref="Triangulation"/> does not triangulate such polygons (innerIntersection), and
    /// GetSimpleTriangulation ignored that: it returned the few triangles the ear clipping finds in holes that are not
    /// connected to the outline. It triangulates the face region by region now, and still returns the points of the polygons
    /// first, as <c>edgeIndizes</c> describes them.
    /// </summary>
    [TestClass]
    public class SimpleTriangulationIntersectingPolygonsTests
    {
        public TestContext TestContext { get; set; }

        private static double Cross(GeoPoint2D a, GeoPoint2D b, GeoPoint2D c) => (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);

        /// <summary>The loops that <paramref name="loopEnds"/> (edgeIndizes) describes.</summary>
        private static List<GeoPoint2D[]> Loops(GeoPoint2D[] uv, int[] loopEnds)
        {
            List<GeoPoint2D[]> res = new List<GeoPoint2D[]>();
            int start = 0;
            foreach (int end in loopEnds)
            {
                res.Add(uv.Skip(start).Take(end - start).ToArray());
                start = end;
            }
            return res;
        }

        /// <summary>The number of pairs of segments of the loops that cross each other in an inner point of both.</summary>
        private static int Crossings(List<GeoPoint2D[]> loops)
        {
            List<(GeoPoint2D a, GeoPoint2D b)> segments = new List<(GeoPoint2D, GeoPoint2D)>();
            foreach (GeoPoint2D[] loop in loops)
            {
                for (int i = 0; i < loop.Length; ++i) segments.Add((loop[i], loop[(i + 1) % loop.Length]));
            }
            int res = 0;
            for (int i = 0; i < segments.Count; ++i)
            {
                for (int j = i + 1; j < segments.Count; ++j)
                {
                    double d1 = Cross(segments[i].a, segments[i].b, segments[j].a), d2 = Cross(segments[i].a, segments[i].b, segments[j].b);
                    double d3 = Cross(segments[j].a, segments[j].b, segments[i].a), d4 = Cross(segments[j].a, segments[j].b, segments[i].b);
                    if (d1 * d2 < 0.0 && d3 * d4 < 0.0) ++res;
                }
            }
            return res;
        }

        /// <summary>
        /// Checks what <see cref="Face.GetSimpleTriangulation"/> promises for a face whose boundary polygons intersect, with
        /// and without inner points: the points of the polygons first, on the edges of their loop; triangles that all have
        /// the orientation of the face, do not overlap and cover an area between <paramref name="minArea"/> and
        /// <paramref name="maxArea"/> (in the parameter space); no point twice among those the triangles use, so the parts
        /// are connected at the crossings.
        /// </summary>
        /// <returns>the number of crossings of the polygons</returns>
        private static int AssertKeepsThePromise(Face face, double precision, double minArea, double maxArea, string what)
        {
            face.GetSimpleTriangulation(precision, true, out GeoPoint[] polygonPoints, out GeoPoint2D[] polygonUv, out int[] polygonIndex, out int[] polygonLoops);
            face.GetSimpleTriangulation(precision, false, out GeoPoint[] points, out GeoPoint2D[] uv, out int[] index, out int[] loops);
            CollectionAssert.AreEqual(polygonLoops, loops, $"{what}: edgeIndizes with and without inner points");
            Assert.IsTrue(loops.Length >= 1, $"{what}: no loop");
            int count = loops[loops.Length - 1];
            List<GeoPoint2D[]> polygons = Loops(uv, loops);
            Assert.AreEqual(1 + face.HoleCount, polygons.Count, $"{what}: one polygon for the outline and one for each hole");
            for (int i = 0; i < polygons.Count; ++i)
            {
                Assert.IsTrue(polygons[i].Length >= 3, $"{what}: loop {i} has {polygons[i].Length} points");
                double area = 0.0;
                for (int j = 0; j < polygons[i].Length; ++j) area += 0.5 * Cross(GeoPoint2D.Origin, polygons[i][j], polygons[i][(j + 1) % polygons[i].Length]);
                Assert.IsTrue(i == 0 ? area > 0.0 : area < 0.0, $"{what}: loop {i} has the area {area}: the outline is counterclockwise, the holes are clockwise");
            }
            foreach ((GeoPoint[] p, GeoPoint2D[] q, int[] tri, string which) in new[] { (polygonPoints, polygonUv, polygonIndex, "no inner points"), (points, uv, index, "inner points") })
            {
                string where = $"{what}, {which}";
                Assert.AreEqual(p.Length, q.Length, where);
                Assert.IsTrue(count <= p.Length, $"{where}: edgeIndizes ends at {count}, there are {p.Length} points");
                for (int i = 0; i < p.Length; ++i) Assert.IsTrue((face.Surface.PointAt(q[i]) | p[i]) < 1e-9, $"{where}: point {i} is not the point of the surface at its u/v");
                // the points of the polygons: the same in both, each on an edge of its loop
                int loop = 0;
                for (int i = 0; i < count; ++i)
                {
                    Assert.AreEqual(uv[i], q[i], $"{where}: point {i} of the polygons");
                    while (i >= loops[loop]) ++loop;
                    Edge[] edges = loop == 0 ? face.OutlineEdges : face.HoleEdges(loop - 1);
                    double distance = edges.Where(e => e.Curve3D != null).Min(e => e.Curve3D.DistanceTo(p[i]));
                    Assert.IsTrue(distance < 1e-4, $"{where}: point {i} is {distance} away from the edges of loop {loop}");
                }
                // the triangles
                Assert.IsTrue(tri.Length >= 3, $"{where}: no triangles");
                double sum = 0.0;
                HashSet<(int, int)> directed = new HashSet<(int, int)>();
                HashSet<(double, double)> used = new HashSet<(double, double)>();
                HashSet<int> usedIndex = new HashSet<int>();
                for (int i = 0; i < tri.Length; i += 3)
                {
                    for (int j = 0; j < 3; ++j)
                    {
                        int a = tri[i + j], b = tri[i + (j + 1) % 3];
                        Assert.IsTrue(a >= 0 && a < p.Length, $"{where}: index {a} of {p.Length} points");
                        Assert.IsTrue(directed.Add((a, b)), $"{where}: the edge {a} -> {b} belongs to two triangles on the same side: they overlap");
                        if (usedIndex.Add(a)) Assert.IsTrue(used.Add((q[a].x, q[a].y)), $"{where}: point {a} is there a second time, the parts are not connected");
                    }
                    double area = 0.5 * Cross(q[tri[i]], q[tri[i + 1]], q[tri[i + 2]]);
                    Assert.IsTrue(area > 0.0, $"{where}: triangle {i / 3} has the area {area} in the parameter space");
                    sum += area;
                }
                Assert.IsTrue(sum >= minArea && sum <= maxArea, $"{where}: the triangles cover {sum}, expected {minArea} to {maxArea}");
                if (which == "no inner points")
                {   // what follows the polygons are the crossings only: each one is a corner of a triangle and on a segment of the polygons
                    for (int i = count; i < p.Length; ++i) Assert.IsTrue(usedIndex.Contains(i), $"{where}: point {i} is not used");
                }
            }
            Assert.IsTrue(points.Length >= polygonPoints.Length, $"{what}: fewer points with inner points");
            return Crossings(polygons);
        }

        private List<Face> ReadFaces(string name)
        {
            string path = System.IO.Path.Combine(this.TestContext.DeploymentDirectory, name);
            Assert.IsTrue(File.Exists(path), name + " missing");
            Project pr;
            using (FileStream stream = File.OpenRead(path)) pr = new JsonSerialize().FromStream(stream) as Project;
            Assert.IsNotNull(pr, "could not load the project");
            List<Face> faces = new List<Face>();
            foreach (IGeoObject go in pr.GetActiveModel())
            {
                if (go is Face f) faces.Add(f);
                else if (go is Shell sh) faces.AddRange(sh.Faces);
                else if (go is Solid so) faces.AddRange(so.Shells[0].Faces);
            }
            return faces;
        }

        /// <summary>
        /// Two holes of this face touch in a single point, and their polygons cross there (see
        /// <see cref="TriangulationRegressionTests.holes_touching_in_one_point_do_not_leak"/>). It returned 18 triangles for
        /// 61 points in 7 loops, which need 71.
        /// </summary>
        [TestMethod]
        [DeploymentItem(@"Files/Faces/TriangulationBug.cdb.json")]
        public void HolesTouchingInOnePoint()
        {
            List<Face> faces = ReadFaces("TriangulationBug.cdb.json");
            Assert.AreEqual(1, faces.Count);
            double exact = faces[0].Area.Area;
            int crossings = AssertKeepsThePromise(faces[0], 0.076973493975904292, 0.99 * exact, exact, "touching holes");
            Assert.IsTrue(crossings > 0, "the polygons do not cross, the test does not test anything");
        }

        /// <summary>
        /// The outline of this face is a circle with a slit and a curve that runs along the circle, see
        /// <see cref="TriangulationRegressionTests.tangential_self_intersection_of_the_outline"/>: the outline intersects itself.
        /// </summary>
        [TestMethod]
        [DeploymentItem(@"Files/Faces/TriangulationBug1.cdb.json")]
        [DataRow(0.2)]
        [DataRow(0.1)]
        [DataRow(0.05)]
        [DataRow(0.01)]
        public void OutlineIntersectingItself(double precision)
        {
            List<Face> faces = ReadFaces("TriangulationBug1.cdb.json");
            Assert.AreEqual(1, faces.Count);
            double exact = faces[0].Area.Area;
            int crossings = AssertKeepsThePromise(faces[0], precision, 0.97 * exact, 1.01 * exact, $"helical cut at {precision}");
            Assert.IsTrue(crossings > 0, "the outline does not cross itself, the test does not test anything");
        }

        /// <summary>
        /// A ring so thin that the chords of the outer circle reach into the inner one, see
        /// <see cref="TriangulationRegressionTests.thin_ring_is_not_filled_completely"/>.
        /// </summary>
        [TestMethod]
        [DataRow(9.99)]
        [DataRow(9.999)]
        public void ThinRing(double innerRadius)
        {
            const double outerRadius = 10.0;
            Border outer = new Border(new Arc2D(GeoPoint2D.Origin, outerRadius, 0.0, Math.PI * 2.0));
            Border inner = new Border(new Arc2D(GeoPoint2D.Origin, innerRadius, 0.3, Math.PI * 2.0));
            Face face = Face.MakeFace(new PlaneSurface(Plane.XYPlane), new SimpleShape(outer, inner));
            double disc = Math.PI * outerRadius * outerRadius;
            int crossings = AssertKeepsThePromise(face, 0.05, 0.0, 0.05 * disc, $"thin ring {innerRadius}");
            Assert.IsTrue(crossings > 0, "the polygons do not cross, the test does not test anything");
        }

        /// <summary>
        /// A disc with a round hole close to its rim: where the hole comes closer to the circle than the chords of the outline
        /// are away from it, the polygon of the hole crosses the polygon of the outline. Whether it does depends on where the
        /// points of the outline are, so the hole is tried at several places.
        /// </summary>
        [TestMethod]
        public void HoleCloseToTheOutline()
        {
            const double radius = 100.0, holeRadius = 10.0, gap = 0.05, precision = 1.0;
            int crossing = 0;
            for (int i = 0; i < 12; ++i)
            {
                double angle = 0.1 + i * 0.07;
                GeoPoint2D center = new GeoPoint2D((radius - holeRadius - gap) * Math.Cos(angle), (radius - holeRadius - gap) * Math.Sin(angle));
                Border outer = new Border(new Arc2D(GeoPoint2D.Origin, radius, 0.0, Math.PI * 2.0));
                Border hole = new Border(new Arc2D(center, holeRadius, 0.0, Math.PI * 2.0));
                Face face = Face.MakeFace(new PlaneSurface(Plane.XYPlane), new SimpleShape(outer, hole));
                double exact = Math.PI * (radius * radius - holeRadius * holeRadius);
                if (AssertKeepsThePromise(face, precision, 0.95 * exact, 1.01 * exact, $"hole at {angle}") > 0) ++crossing;
            }
            Assert.IsTrue(crossing > 0, "the polygons never cross, the test does not test anything");
        }

        /// <summary>
        /// A narrow face between an arc and two lines that meet just inside the arc: at a coarse precision the chord of the arc
        /// passes behind the corner of the lines, and the outline intersects itself there. Whether it does depends on where
        /// the points of the arc are, so the corner is tried at several places.
        /// </summary>
        [TestMethod]
        [DataRow(0.2)]
        [DataRow(0.1)]
        public void NarrowFaceWithACornerAtTheArc(double precision)
        {
            const double radius = 50.0, gap = 0.02;
            GeoPoint2D left = new GeoPoint2D(-20.0, 0.0), right = new GeoPoint2D(20.0, 0.0);
            GeoPoint2D center = new GeoPoint2D(0.0, Math.Sqrt(radius * radius - 400.0)); // above the chord, the arc runs below it
            int crossing = 0;
            for (int i = 0; i < 12; ++i)
            {
                double angle = -Math.PI / 2.0 + (i - 5.5) * 0.05;
                GeoPoint2D corner = new GeoPoint2D(center.x + (radius - gap) * Math.Cos(angle), center.y + (radius - gap) * Math.Sin(angle));
                Border outline = new Border(new ICurve2D[] { new Arc2D(center, radius, left, right, true), new Line2D(right, corner), new Line2D(corner, left) });
                Face face = Face.MakeFace(new PlaneSurface(Plane.XYPlane), new SimpleShape(outline));
                double exact = face.Area.Area;
                Assert.IsTrue(exact > 20.0 && exact < 80.0, $"the face has the area {exact}");
                if (AssertKeepsThePromise(face, precision, 0.6 * exact, 1.01 * exact, $"corner at {angle}, precision {precision}") > 0) ++crossing;
            }
            Assert.IsTrue(crossing > 0, "the outline never crosses itself, the test does not test anything");
        }
    }
}
