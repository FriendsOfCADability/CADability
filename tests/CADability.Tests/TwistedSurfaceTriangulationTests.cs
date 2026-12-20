using CADability.GeoObject;
using CADability.Shapes;

namespace CADability.Tests
{
    /// <summary>
    /// The triangulation of twisted faces on surfaces other than a <see cref="RuledSurface"/> or a NURBS surface with a
    /// single linear span (<see cref="RuledFaceTriangulationTests"/>): a line turned about an axis it is skew to (a
    /// hyperboloid of one sheet, <see cref="SurfaceOfRevolution"/>), a line moved along a helix (a helicoid,
    /// <see cref="HelicalSweepSurface"/> and <see cref="HelicalSurface"/>) and a <see cref="NurbsSurface"/> that is linear with
    /// several spans in one direction. All of them have straight parameter lines along which the normal turns, the triangles
    /// spanned along these lines cannot follow it, and the deflection does not show it. They are cut into strips now like the
    /// other ruled faces (<see cref="RuledFaceStrips"/>); a linear NURBS surface with several spans is also cut along its kinks.
    /// </summary>
    [TestClass]
    public class TwistedSurfaceTriangulationTests
    {
        private static Face MakeFace(string name)
        {
            switch (name)
            {
                case "hyperboloid":
                    {   // a line skew to the z-axis, 30 away from it, turned about the axis by half a turn
                        Line line = Line.TwoPoints(new GeoPoint(30, -50, -40), new GeoPoint(30, 50, 40));
                        SurfaceOfRevolution surface = new SurfaceOfRevolution(line, GeoPoint.Origin, GeoVector.ZAxis);
                        return Face.MakeFace(surface, new BoundingRect(0, 0, Math.PI, 1));
                    }
                case "hyperboloidNarrow":
                    {   // the line passes the axis at a distance of 3: the normal turns by almost 180 degrees along it
                        Line line = Line.TwoPoints(new GeoPoint(3, -50, -40), new GeoPoint(3, 50, 40));
                        SurfaceOfRevolution surface = new SurfaceOfRevolution(line, GeoPoint.Origin, GeoVector.ZAxis);
                        return Face.MakeFace(surface, new BoundingRect(0, 0, Math.PI, 1));
                    }
                case "helicoid":
                    {   // a line perpendicular to the axis, from 5 to 50 away from it, one turn with a pitch of 40
                        Line line = Line.TwoPoints(new GeoPoint(5, 0, 0), new GeoPoint(50, 0, 0));
                        HelicalSweepSurface surface = new HelicalSweepSurface(line, 40, new Axis(GeoPoint.Origin, GeoVector.ZAxis));
                        return Face.MakeFace(surface, new BoundingRect(0, 0, 1, 2 * Math.PI));
                    }
                case "helicoidAxis":
                    {   // a line through the axis: the normal turns by 165 degrees along it
                        Line line = Line.TwoPoints(new GeoPoint(-50, 0, 0), new GeoPoint(50, 0, 0));
                        HelicalSweepSurface surface = new HelicalSweepSurface(line, 40, new Axis(GeoPoint.Origin, GeoVector.ZAxis));
                        return Face.MakeFace(surface, new BoundingRect(0, 0, 1, Math.PI));
                    }
                case "helicalSurface":
                    {   // the first helicoid as a HelicalSurface, with u and v exchanged
                        Line line = Line.TwoPoints(new GeoPoint(5, 0, 0), new GeoPoint(50, 0, 0));
                        HelicalSurface surface = new HelicalSurface(line, GeoPoint.Origin, GeoVector.ZAxis, 40, 0, 1);
                        return Face.MakeFace(surface, new BoundingRect(0, 0, 2 * Math.PI, 1));
                    }
                case "helicalSurfaceSteep":
                    {   // a quarter turn with a large pitch
                        Line line = Line.TwoPoints(new GeoPoint(2, 0, 0), new GeoPoint(50, 0, 0));
                        HelicalSurface surface = new HelicalSurface(line, GeoPoint.Origin, GeoVector.ZAxis, 400, 0, 1);
                        return Face.MakeFace(surface, new BoundingRect(0, 0, Math.PI / 2, 1));
                    }
                // three rows of poles on half circles, each row turned against the one before: two twisted spans with a kink between them
                case "spans31": return LinearSpans(false, new[] { 0.0, 0.6, 1.2 }, new[] { 0.0, 2.5, 5.0 }, new[] { 52.0, 52.0, 52.0 });
                case "spans13": return LinearSpans(true, new[] { 0.0, 0.6, 1.2 }, new[] { 0.0, 2.5, 5.0 }, new[] { 52.0, 52.0, 52.0 });
                // turned forth and back: the normals at the two ends of a ruling are the same
                case "backAndForth31": return LinearSpans(false, new[] { 0.0, 1.2, 0.0 }, new[] { 0.0, 5.0, 10.0 }, new[] { 52.0, 52.0, 52.0 });
                case "backAndForth13": return LinearSpans(true, new[] { 0.0, 1.2, 0.0 }, new[] { 0.0, 5.0, 10.0 }, new[] { 52.0, 52.0, 52.0 });
                // two cones: no twist, but a kink
                case "cones31": return LinearSpans(false, new[] { 0.0, 0.0, 0.0 }, new[] { 0.0, 5.0, 10.0 }, new[] { 52.0, 40.0, 52.0 });
                case "cones13": return LinearSpans(true, new[] { 0.0, 0.0, 0.0 }, new[] { 0.0, 5.0, 10.0 }, new[] { 52.0, 40.0, 52.0 });
                // developable or planar surfaces of the same kinds
                case "revolvedCone":
                    return Face.MakeFace(new SurfaceOfRevolution(Line.TwoPoints(new GeoPoint(20, 0, 0), new GeoPoint(40, 0, 50)), GeoPoint.Origin, GeoVector.ZAxis), new BoundingRect(0, 0, Math.PI, 1));
                case "revolvedCylinder":
                    return Face.MakeFace(new SurfaceOfRevolution(Line.TwoPoints(new GeoPoint(30, 0, 0), new GeoPoint(30, 0, 50)), GeoPoint.Origin, GeoVector.ZAxis), new BoundingRect(0, 0, Math.PI, 1));
                case "revolvedPlane":
                    return Face.MakeFace(new SurfaceOfRevolution(Line.TwoPoints(new GeoPoint(10, 0, 0), new GeoPoint(40, 0, 0)), GeoPoint.Origin, GeoVector.ZAxis), new BoundingRect(0, 0, Math.PI, 1));
                case "helicalCylinder": // a line parallel to the axis
                    return Face.MakeFace(new HelicalSurface(Line.TwoPoints(new GeoPoint(30, 0, 0), new GeoPoint(30, 0, 10)), GeoPoint.Origin, GeoVector.ZAxis, 40, 0, 1), new BoundingRect(0, 0, Math.PI, 1));
                case "cylinder31": return LinearSpans(false, new[] { 0.0, 0.0, 0.0 }, new[] { 0.0, 5.0, 10.0 }, new[] { 52.0, 52.0, 52.0 });
                case "cylinder13": return LinearSpans(true, new[] { 0.0, 0.0, 0.0 }, new[] { 0.0, 5.0, 10.0 }, new[] { 52.0, 52.0, 52.0 });
                default:
                    throw new ArgumentException(name);
            }
        }

        /// <summary>
        /// A NURBS surface of degree 3 in one direction and of degree 1 with several spans in the other: rows of poles on
        /// half circles with the <paramref name="radii"/>, turned by <paramref name="angles"/>, at the <paramref name="heights"/>.
        /// </summary>
        private static Face LinearSpans(bool linearInU, double[] angles, double[] heights, double[] radii)
        {
            const int poleCount = 12;
            int rows = angles.Length;
            double[] knots = new double[poleCount - 2];
            int[] mults = new int[poleCount - 2];
            for (int i = 0; i < knots.Length; i++)
            {
                knots[i] = (double)i / (knots.Length - 1);
                mults[i] = (i == 0 || i == knots.Length - 1) ? 4 : 1;
            }
            double[] linearKnots = new double[rows];
            int[] linearMults = new int[rows];
            for (int i = 0; i < rows; i++)
            {
                linearKnots[i] = (double)i / (rows - 1);
                linearMults[i] = (i == 0 || i == rows - 1) ? 2 : 1;
            }
            GeoPoint[,] poles = linearInU ? new GeoPoint[rows, poleCount] : new GeoPoint[poleCount, rows];
            for (int i = 0; i < poleCount; i++)
            {
                for (int j = 0; j < rows; j++)
                {
                    double t = Math.PI * i / (poleCount - 1) + angles[j];
                    GeoPoint p = new GeoPoint(radii[j] * Math.Cos(t), radii[j] * Math.Sin(t), heights[j]);
                    if (linearInU) poles[j, i] = p;
                    else poles[i, j] = p;
                }
            }
            NurbsSurface surface = linearInU
                ? new NurbsSurface(poles, null, linearKnots, knots, linearMults, mults, 1, 3, false, false)
                : new NurbsSurface(poles, null, knots, linearKnots, mults, linearMults, 3, 1, false, false);
            return Face.MakeFace(surface, new BoundingRect(0, 0, 1, 1));
        }

        /// <summary>
        /// The triangulated area is within <paramref name="bound"/> (in percent) of the integrated area. The errors before
        /// the faces were cut are in <paramref name="before"/>, they are the same for <see cref="Face.GetTriangulation(double, out GeoPoint[], out GeoPoint2D[], out int[], out BoundingBox)"/>
        /// and <see cref="Face.GetSimpleTriangulation"/>.
        /// </summary>
        [TestMethod]
        [DataRow("hyperboloid", 1e-2, 3.0, 41.8)] // now -2.7 %
        [DataRow("hyperboloid", 1e-3, 0.5, 9.9)] // -0.28 %
        [DataRow("hyperboloid", 1e-4, 0.1, 6.5)] // -0.03 %
        [DataRow("hyperboloidNarrow", 1e-3, 1.0, 2.7)] // -0.43 %
        [DataRow("hyperboloidNarrow", 1e-4, 0.1, 9.8)] // -0.04 %
        [DataRow("helicoid", 1e-3, 0.2, 0.32)] // 0.08 %
        [DataRow("helicoid", 1e-4, 0.05, 0.16)] // -0.02 %
        [DataRow("helicoidAxis", 1e-2, 3.0, 88.4)] // -0.14 %
        [DataRow("helicoidAxis", 1e-3, 0.5, 7.7)] // 0.05 %
        [DataRow("helicoidAxis", 1e-4, 0.1, 1.3)] // -0.02 %
        [DataRow("helicalSurface", 1e-3, 0.2, 0.32)] // 0.08 %
        [DataRow("helicalSurface", 1e-4, 0.05, 0.16)] // -0.02 %
        [DataRow("helicalSurfaceSteep", 1e-2, 3.0, 4.1)] // 1.0 %
        [DataRow("helicalSurfaceSteep", 1e-3, 0.5, 0.87)] // 0.28 %
        [DataRow("helicalSurfaceSteep", 1e-4, 0.1, 0.15)] // 0.02 %
        [DataRow("spans31", 1e-2, 8.0, -21.4)] // -5.4 %
        [DataRow("spans31", 1e-3, 2.0, -6.2)] // -1.0 %
        [DataRow("spans31", 1e-4, 0.5, 1.7)] // 0.14 %
        [DataRow("spans13", 1e-2, 8.0, -21.4)]
        [DataRow("spans13", 1e-3, 2.0, -6.2)]
        [DataRow("backAndForth31", 1e-2, 6.0, 9.6)] // -4.7 %
        [DataRow("backAndForth31", 1e-3, 1.0, -2.0)] // -0.46 %
        [DataRow("backAndForth13", 1e-2, 6.0, 9.6)]
        [DataRow("backAndForth13", 1e-3, 1.0, -2.0)]
        [DataRow("cones31", 1e-2, 1.0, 16.5)] // 0.31 %
        [DataRow("cones31", 1e-3, 0.2, -1.9)] // 0.05 %
        [DataRow("cones31", 1e-4, 0.05, -0.30)] // -0.004 %
        [DataRow("cones13", 1e-2, 1.0, 16.5)]
        [DataRow("cones13", 1e-3, 0.2, -1.9)]
        public void AreaOfATwistedFace(string name, double relativePrecision, double bound, double before)
        {
            Assert.IsTrue(Math.Abs(before) > bound, "the bound tells the old triangulation from the new one");
            Face face = MakeFace(name);
            double precision = relativePrecision * face.GetExtent(0.0).Size;
            double expected = RuledFaceTriangulationTests.IntegratedArea(face.Surface, face.Area.GetExtent());
            face.GetTriangulation(precision, out GeoPoint[] points, out GeoPoint2D[] uv, out int[] index, out _);
            double error = (RuledFaceTriangulationTests.TriangulatedArea(points, index) / expected - 1.0) * 100.0;
            Assert.IsTrue(Math.Abs(error) < bound, $"{name} at {relativePrecision}: the area is off by {error:F3} %, {index.Length / 3} triangles");
            // the triangles cover the face exactly once
            Assert.AreEqual(face.Area.Area, RuledFaceTriangulationTests.AreaInParameterSpace(uv, index, name), 1e-9 * face.Area.Area, $"{name}: area in the parameter space");

            face = MakeFace(name);
            face.GetSimpleTriangulation(precision, false, out points, out uv, out index, out _);
            error = (RuledFaceTriangulationTests.TriangulatedArea(points, index) / expected - 1.0) * 100.0;
            Assert.IsTrue(Math.Abs(error) < bound, $"{name} at {relativePrecision}, simple triangulation: the area is off by {error:F3} %, {index.Length / 3} triangles");
            Assert.AreEqual(face.Area.Area, RuledFaceTriangulationTests.AreaInParameterSpace(uv, index, name), 1e-9 * face.Area.Area, $"{name}: area in the parameter space, simple triangulation");
        }

        /// <summary>
        /// The number of triangles stays in the order of what a sphere of this size needs (6100 at a thousandth, 128000 at a
        /// ten-thousandth). Hyperboloid: 800 and 5986, helicoid through the axis: 900 and 7220, two spans that are each twisted
        /// like the band of <see cref="RuledFaceTriangulationTests"/>: 6254 and 47248. The two cones need fewer triangles than
        /// before, when the triangles did not follow the kink: 108 instead of 268, 532 instead of 2308.
        /// </summary>
        [TestMethod]
        [DataRow("hyperboloid", 1e-3, 1500)]
        [DataRow("hyperboloid", 1e-4, 12000)]
        [DataRow("helicoidAxis", 1e-3, 1500)]
        [DataRow("helicoidAxis", 1e-4, 12000)]
        [DataRow("helicoid", 1e-3, 600)]
        [DataRow("spans31", 1e-3, 10000)]
        [DataRow("spans13", 1e-4, 80000)]
        [DataRow("cones31", 1e-3, 200)]
        [DataRow("cones13", 1e-4, 1000)]
        public void NumberOfTrianglesOfATwistedFace(string name, double relativePrecision, int maximum)
        {
            Face face = MakeFace(name);
            face.GetTriangulation(relativePrecision * face.GetExtent(0.0).Size, out _, out _, out int[] index, out _);
            Assert.IsTrue(index.Length / 3 < maximum, $"{name} at {relativePrecision}: {index.Length / 3} triangles");
        }

        /// <summary>
        /// Surfaces of the same kinds without twist and without kink are not cut and triangulate exactly as before: the cone,
        /// the cylinder and the plane as a <see cref="SurfaceOfRevolution"/> of a line, the cylinder as a
        /// <see cref="HelicalSurface"/> and as a NURBS surface with two linear spans.
        /// </summary>
        [TestMethod]
        [DataRow("revolvedCone")]
        [DataRow("revolvedCylinder")]
        [DataRow("revolvedPlane")]
        [DataRow("helicalCylinder")]
        [DataRow("cylinder31")]
        [DataRow("cylinder13")]
        public void AFaceWithoutTwistIsNotCut(string name)
        {
            Face face = MakeFace(name);
            BoundingRect ext = face.Area.GetExtent();
            GeoPoint2D[][] outline = { new[] { new GeoPoint2D(ext.Left, ext.Bottom), new GeoPoint2D(ext.Right, ext.Bottom), new GeoPoint2D(ext.Right, ext.Top), new GeoPoint2D(ext.Left, ext.Top) } };
            foreach (double relativePrecision in new[] { 1e-2, 1e-4, 1e-6 })
            {
                Assert.IsNull(RuledFaceStrips.Split(outline, face.Surface, relativePrecision * face.GetExtent(0.0).Size), $"{name} at {relativePrecision}");
            }
        }

        /// <summary>
        /// The cut along a kink goes through the points that the polygons have on the kink: the outline with two corners and a
        /// whole segment on it, a hole that touches it from below, one that touches it from above and one that crosses it
        /// with a corner on it. The regions are the face, each of them is on one side of the kink, and every point of the
        /// polygons is still there.
        /// </summary>
        [TestMethod]
        [DataRow("cones31")]
        [DataRow("cones13")]
        [DataRow("backAndForth31")]
        [DataRow("backAndForth13")]
        public void StripsOfAFaceWithPointsOnTheKink(string name)
        {
            Face face = MakeFace(name);
            bool ruledInV = name.EndsWith("31");
            GeoPoint2D at(double across, double along) => ruledInV ? new GeoPoint2D(across, along) : new GeoPoint2D(along, across);
            GeoPoint2D[] loop(params GeoPoint2D[] points)
            {   // exchanging u and v mirrors the polygon
                if (!ruledInV) Array.Reverse(points);
                return points;
            }
            // the outline has corners on the kink at both sides and a notch from above whose bottom lies on the kink
            GeoPoint2D[] outline = loop(at(0, 0), at(1, 0), at(1, 0.5), at(0.9, 1), at(0.5, 1), at(0.5, 0.5), at(0.4, 0.5), at(0.4, 1), at(0, 1), at(0.05, 0.5));
            GeoPoint2D[] fromBelow = loop(at(0.1, 0.2), at(0.2, 0.2), at(0.15, 0.5)); // the tip touches the kink
            GeoPoint2D[] fromAbove = loop(at(0.25, 0.8), at(0.3, 0.5), at(0.35, 0.8)); // touches it from above, and stays a hole
            GeoPoint2D[] across = loop(at(0.6, 0.3), at(0.7, 0.3), at(0.7, 0.5), at(0.65, 0.7), at(0.6, 0.6)); // crosses the kink, with a corner on it
            GeoPoint2D[][] polygons = { outline, fromBelow, fromAbove, across };
            double expected = Math.Abs(GeoPoint2D.Area(outline)) - Math.Abs(GeoPoint2D.Area(fromBelow)) - Math.Abs(GeoPoint2D.Area(fromAbove)) - Math.Abs(GeoPoint2D.Area(across));
            GeoPoint2D[][][]? regions = RuledFaceStrips.Split(polygons, face.Surface, 1e-3 * face.GetExtent(0.0).Size);
            Assert.IsNotNull(regions);
            HashSet<(double, double)> points = new HashSet<(double, double)>();
            double sum = 0.0;
            foreach (GeoPoint2D[][] region in regions)
            {
                Assert.IsTrue(region[0].Length >= 3);
                Assert.IsTrue(GeoPoint2D.Area(region[0]) > 0.0, "the outline of a region is counterclockwise");
                sum += GeoPoint2D.Area(region[0]);
                bool below = false, above = false;
                for (int i = 0; i < region.Length; i++)
                {
                    if (i > 0) sum -= Math.Abs(GeoPoint2D.Area(region[i]));
                    for (int j = 0; j < region[i].Length; j++)
                    {
                        GeoPoint2D p = region[i][j], next = region[i][(j + 1) % region[i].Length];
                        Assert.IsFalse(p.x == next.x && p.y == next.y, "a point is there twice");
                        points.Add((p.x, p.y));
                        double along = ruledInV ? p.y : p.x;
                        below |= along < 0.5;
                        above |= along > 0.5;
                    }
                }
                Assert.IsFalse(below && above, "a region reaches over the kink");
            }
            Assert.AreEqual(expected, sum, 1e-9);
            foreach (GeoPoint2D[] polygon in polygons)
            {
                foreach (GeoPoint2D p in polygon) Assert.IsTrue(points.Contains((p.x, p.y)), $"the point {p} of a polygon is in no region");
            }
        }

        /// <summary>
        /// <see cref="Face.GetSimpleTriangulation"/> keeps its promise for these faces as well: the points of the outline
        /// come first and unchanged, also those on a kink, and the strips are one connected mesh.
        /// </summary>
        [TestMethod]
        [DataRow("hyperboloid", 1e-3)]
        [DataRow("helicoidAxis", 1e-3)]
        [DataRow("helicalSurfaceSteep", 1e-3)]
        [DataRow("spans31", 1e-2)]
        [DataRow("spans13", 1e-3)]
        [DataRow("backAndForth31", 1e-3)]
        [DataRow("cones31", 1e-3)]
        [DataRow("cones13", 1e-2)]
        [DataRow("revolvedCone", 1e-3)]
        public void SimpleTriangulationKeepsTheOutlineFirst(string name, double relativePrecision)
        {
            Face face = MakeFace(name);
            RuledFaceTriangulationTests.AssertSimpleTriangulationKeepsThePolygons(face, relativePrecision * face.GetExtent(0.0).Size, name);
        }

        /// <summary>
        /// A face with a round hole across the kink and a square hole with two corners on it, triangulated: the area is
        /// right, the triangles cover the face once, and the simple triangulation keeps the points of the polygons first.
        /// Before, the triangles went across the kink, at a thousandth of the size: the area of the two cones was 0.75 % too
        /// small with 138 triangles (now 0.12 % with 140), that of the surface turned forth and back 3.0 % and 5.3 % too
        /// large (now 0.17 % too small).
        /// </summary>
        [TestMethod]
        [DataRow("cones31", 1e-3, 0.3)]
        [DataRow("cones13", 1e-3, 0.3)]
        [DataRow("backAndForth31", 1e-3, 1.5)]
        [DataRow("backAndForth13", 1e-3, 1.5)]
        public void TrimmedFaceWithHolesOnTheKink(string name, double relativePrecision, double bound)
        {
            ISurface surface = MakeFace(name).Surface;
            bool ruledInV = name.EndsWith("31");
            GeoPoint2D at(double across, double along) => ruledInV ? new GeoPoint2D(across, along) : new GeoPoint2D(along, across);
            GeoPoint2D center = at(0.3, 0.5);
            const double radius = 0.15;
            GeoPoint2D[] square = { at(0.6, 0.5), at(0.7, 0.3), at(0.8, 0.5), at(0.7, 0.7) };
            if (GeoPoint2D.Area(square) < 0) Array.Reverse(square);
            SimpleShape shape = new SimpleShape(Border.MakeRectangle(0, 1, 0, 1), Border.MakeCircle(center, radius), new Border(square));
            Face face = Face.MakeFace(surface.Clone(), shape);
            Assert.AreEqual(2, face.HoleCount);
            // the area of the face, integrated with the midpoint rule over the cells whose middle is in the face
            const int n = 1000;
            double expected = 0.0;
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++)
                {
                    GeoPoint2D uv = new GeoPoint2D((i + 0.5) / n, (j + 0.5) / n);
                    if ((uv | center) < radius) continue;
                    GeoPoint2D inFrame = ruledInV ? uv : new GeoPoint2D(uv.y, uv.x);
                    if (Math.Abs(inFrame.x - 0.7) / 0.1 + Math.Abs(inFrame.y - 0.5) / 0.2 < 1.0) continue;
                    surface.DerivativeAt(uv, out _, out GeoVector su, out GeoVector sv);
                    expected += (su ^ sv).Length / n / n;
                }
            }
            double precision = relativePrecision * face.GetExtent(0.0).Size;
            face.GetTriangulation(precision, out GeoPoint[] points, out GeoPoint2D[] uvs, out int[] index, out _);
            double error = (RuledFaceTriangulationTests.TriangulatedArea(points, index) / expected - 1.0) * 100.0;
            Assert.IsTrue(Math.Abs(error) < bound, $"{name} at {relativePrecision}: the area is off by {error:F3} %, {index.Length / 3} triangles");
            double inParameterSpace = RuledFaceTriangulationTests.AreaInParameterSpace(uvs, index, name);
            Assert.AreEqual(face.Area.Area, inParameterSpace, 0.01 * face.Area.Area, $"{name}: area in the parameter space");
            face.GetSimpleTriangulation(precision, false, out points, out uvs, out index, out _);
            error = (RuledFaceTriangulationTests.TriangulatedArea(points, index) / expected - 1.0) * 100.0;
            Assert.IsTrue(Math.Abs(error) < bound, $"{name} at {relativePrecision}, simple triangulation: the area is off by {error:F3} %, {index.Length / 3} triangles");
            Assert.AreEqual(inParameterSpace, RuledFaceTriangulationTests.AreaInParameterSpace(uvs, index, name), 1e-9, $"{name}: area in the parameter space, simple triangulation");
            RuledFaceTriangulationTests.AssertSimpleTriangulationKeepsThePolygons(face, precision, name);
        }

        /// <summary>
        /// A hyperboloid as <see cref="Make3D.MakeRevolution"/> makes it from a line that is skew to the axis, a full turn.
        /// Its area is integrated along the line; the triangles made it 9.9 %
        /// too large at a precision of a thousandth of its size, now it is 0.27 % too small.
        /// </summary>
        [TestMethod]
        public void RevolvedSkewLine()
        {
            Line line = Line.TwoPoints(new GeoPoint(30, -50, -40), new GeoPoint(30, 50, 40));
            IGeoObject revolved = Make3D.MakeRevolution(line, GeoPoint.Origin, GeoVector.ZAxis, 2 * Math.PI, null);
            List<Face> faces = new List<Face>();
            if (revolved is Face single) faces.Add(single);
            else if (revolved is Shell shell) faces.AddRange(shell.Faces);
            Assert.IsTrue(faces.Count > 0, revolved?.GetType().Name);
            // the point (30, y, 0.8 y) of the line is r = sqrt(900 + y²) away from the axis; the meridian through it rises by
            // 0.8 and moves away from the axis by y / r per y, so the area per y and per angle is sqrt(y² + 0.64 r²)
            const int n = 100000;
            double expected = 0.0;
            for (int i = 0; i < n; i++)
            {
                double y = -50 + (i + 0.5) * 100.0 / n;
                expected += Math.Sqrt(y * y + 0.64 * (900 + y * y)) * 100.0 / n;
            }
            expected *= 2 * Math.PI;
            double size = revolved.GetExtent(0.0).Size;
            double area = 0.0, simpleArea = 0.0;
            foreach (Face face in faces)
            {
                Assert.IsInstanceOfType(face.Surface, typeof(SurfaceOfRevolution));
                face.GetTriangulation(1e-3 * size, out GeoPoint[] points, out _, out int[] index, out _);
                area += RuledFaceTriangulationTests.TriangulatedArea(points, index);
                ((Face)face.Clone()).GetSimpleTriangulation(1e-3 * size, false, out points, out _, out index, out _);
                simpleArea += RuledFaceTriangulationTests.TriangulatedArea(points, index);
            }
            Assert.AreEqual(expected, area, 0.005 * expected, "area of the triangulation");
            Assert.AreEqual(expected, simpleArea, 0.005 * expected, "area of the simple triangulation");
        }
    }
}
