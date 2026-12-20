using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// The triangulation of a twisted ruled face: a face between two curves whose normal turns along the rulings. The
    /// triangles spanned from curve to curve made the area up to 46 % too large at a precision of a hundredth of the size of
    /// the face and 10 % at a thousandth, in all three forms of the same geometry: a <see cref="RuledSurface"/> made by
    /// <see cref="Make3D.MakeRuledShell"/> and a <see cref="NurbsSurface"/> of degree (3, 1) or (1, 3), the form in which
    /// STEP files bring such faces. The face is cut into strips across the rulings now (<see cref="RuledFaceStrips"/>).
    /// </summary>
    [TestClass]
    public class RuledFaceTriangulationTests
    {
        private const int PoleCount = 12;

        /// <summary>The two curves of a face, as functions of a parameter from 0 to 1 that give the poles of two cubic B-splines.</summary>
        private static (Func<double, GeoPoint> first, Func<double, GeoPoint> second) Curves(string name)
        {
            switch (name)
            {
                case "band": // a flat band of height 5 on a radius of about 50, twisted by 1.2 rad: the normal turns by almost 180 degrees
                    return (t => new GeoPoint(52 * Math.Cos(Math.PI * t), 52 * Math.Sin(Math.PI * t), 0),
                        t => new GeoPoint(52 * Math.Cos(Math.PI * t + 1.2), 52 * Math.Sin(Math.PI * t + 1.2), 5));
                case "wave": // two different waves
                    return (t => new GeoPoint(100 * t, 14 * Math.Sin(2 * Math.PI * t), 0),
                        t => new GeoPoint(100 * t, 15 + 12 * Math.Cos(3 * Math.PI * t), 30));
                case "ellipse": // half an ellipse and half a circle that is turned by 1 rad
                    return (t => new GeoPoint(60 * Math.Cos(Math.PI * t), 30 * Math.Sin(Math.PI * t), 0),
                        t => new GeoPoint(40 * Math.Cos(Math.PI * t + 1.0), 40 * Math.Sin(Math.PI * t + 1.0), 50));
                case "skew": // two skew lines: a hyperbolic paraboloid, all its parameter lines are straight
                    return (t => new GeoPoint(100 * t, 0, 0), t => new GeoPoint(0, 100 * t, 40));
                case "cone": // a developable surface: the normal is the same all along a ruling
                    return (t => new GeoPoint(52 * Math.Cos(Math.PI * t), 52 * Math.Sin(Math.PI * t), 0),
                        t => new GeoPoint(20 * Math.Cos(Math.PI * t), 20 * Math.Sin(Math.PI * t), 40));
                case "cylinder": // also developable
                    return (t => new GeoPoint(100 * t, 14 * Math.Sin(2 * Math.PI * t), 0),
                        t => new GeoPoint(100 * t, 14 * Math.Sin(2 * Math.PI * t), 30));
                default:
                    throw new ArgumentException(name);
            }
        }

        /// <summary>
        /// The face between the two curves in one of three forms: "ruled" from <see cref="Make3D.MakeRuledShell"/>,
        /// "nurbs31" and "nurbs13" as NURBS surfaces that are linear in v or in u. All three are exactly the same geometry.
        /// </summary>
        private static Face MakeFace(string name, string form)
        {
            (Func<double, GeoPoint> first, Func<double, GeoPoint> second) = Curves(name);
            GeoPoint[] p1 = new GeoPoint[PoleCount], p2 = new GeoPoint[PoleCount];
            for (int i = 0; i < PoleCount; i++)
            {
                p1[i] = first((double)i / (PoleCount - 1));
                p2[i] = second((double)i / (PoleCount - 1));
            }
            double[] knots = new double[PoleCount - 2];
            int[] mults = new int[PoleCount - 2];
            for (int i = 0; i < knots.Length; i++)
            {
                knots[i] = (double)i / (knots.Length - 1);
                mults[i] = (i == 0 || i == knots.Length - 1) ? 4 : 1;
            }
            double[] linearKnots = { 0, 1 };
            int[] linearMults = { 2, 2 };
            switch (form)
            {
                case "ruled":
                    {
                        BSpline b1 = BSpline.Construct();
                        b1.SetData(3, p1, null, knots, mults, false);
                        BSpline b2 = BSpline.Construct();
                        b2.SetData(3, p2, null, knots, mults, false);
                        GeoObject.Path path1 = GeoObject.Path.Construct();
                        path1.Set(new ICurve[] { b1 });
                        GeoObject.Path path2 = GeoObject.Path.Construct();
                        path2.Set(new ICurve[] { b2 });
                        Shell shell = (Shell)Make3D.MakeRuledShell(path1, path2, null);
                        Assert.AreEqual(1, shell.Faces.Length);
                        Assert.IsInstanceOfType(shell.Faces[0].Surface, typeof(RuledSurface));
                        return shell.Faces[0];
                    }
                case "nurbs31":
                    {
                        GeoPoint[,] poles = new GeoPoint[PoleCount, 2];
                        for (int i = 0; i < PoleCount; i++)
                        {
                            poles[i, 0] = p1[i];
                            poles[i, 1] = p2[i];
                        }
                        NurbsSurface surface = new NurbsSurface(poles, null, knots, linearKnots, mults, linearMults, 3, 1, false, false);
                        return Face.MakeFace(surface, new BoundingRect(0, 0, 1, 1));
                    }
                case "nurbs13":
                    {
                        GeoPoint[,] poles = new GeoPoint[2, PoleCount];
                        for (int i = 0; i < PoleCount; i++)
                        {
                            poles[0, i] = p1[i];
                            poles[1, i] = p2[i];
                        }
                        NurbsSurface surface = new NurbsSurface(poles, null, linearKnots, knots, linearMults, mults, 1, 3, false, false);
                        return Face.MakeFace(surface, new BoundingRect(0, 0, 1, 1));
                    }
                default:
                    throw new ArgumentException(form);
            }
        }

        /// <summary>The area of the surface over <paramref name="domain"/>, integrated with the midpoint rule.</summary>
        internal static double IntegratedArea(ISurface surface, BoundingRect domain)
        {
            const int n = 600;
            double sum = 0.0;
            double du = domain.Width / n, dv = domain.Height / n;
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++)
                {
                    surface.DerivativeAt(new GeoPoint2D(domain.Left + (i + 0.5) * du, domain.Bottom + (j + 0.5) * dv), out _, out GeoVector su, out GeoVector sv);
                    sum += (su ^ sv).Length;
                }
            }
            return sum * du * dv;
        }

        internal static double TriangulatedArea(GeoPoint[] points, int[] index)
        {
            double sum = 0.0;
            for (int i = 0; i < index.Length; i += 3)
            {
                sum += ((points[index[i + 1]] - points[index[i]]) ^ (points[index[i + 2]] - points[index[i]])).Length / 2.0;
            }
            return sum;
        }

        /// <summary>The area of the triangles in the parameter space; fails when a triangle is degenerate or turned over.</summary>
        internal static double AreaInParameterSpace(GeoPoint2D[] uv, int[] index, string what)
        {
            double sum = 0.0;
            for (int i = 0; i < index.Length; i += 3)
            {
                GeoPoint2D a = uv[index[i]], b = uv[index[i + 1]], c = uv[index[i + 2]];
                double area = ((b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x)) / 2.0;
                Assert.IsTrue(area > 0.0, $"{what}: triangle {i / 3} is degenerate or clockwise in the parameter space");
                sum += area;
            }
            return sum;
        }

        private static readonly string[] forms = { "ruled", "nurbs31", "nurbs13" };

        /// <summary>
        /// The triangulated area of a twisted face is within <paramref name="bound"/> (in percent) of the integrated area.
        /// Before the fix the errors were, at a hundredth and a thousandth of the size: band 45.8 % and 9.7 %, wave 7.9 % and
        /// 4.9 %, ellipse 10.0 % and 9.1 %, skew lines 5.0 % and 0.96 %. Now: band -2.7 % and -0.24 %, wave 0.94 % and
        /// 0.10 %, ellipse 0.46 % and 0.01 %, skew lines 1.7 % and 0.45 %.
        /// </summary>
        [TestMethod]
        [DataRow("band", 1e-2, 3.0)]
        [DataRow("band", 1e-3, 0.5)]
        [DataRow("wave", 1e-2, 3.0)]
        [DataRow("wave", 1e-3, 0.5)]
        [DataRow("ellipse", 1e-2, 3.0)]
        [DataRow("ellipse", 1e-3, 0.5)]
        [DataRow("skew", 1e-2, 3.0)]
        [DataRow("skew", 1e-3, 0.5)]
        public void AreaOfATwistedFace(string name, double relativePrecision, double bound)
        {
            foreach (string form in forms)
            {
                Face face = MakeFace(name, form);
                double precision = relativePrecision * face.GetExtent(0.0).Size;
                double expected = IntegratedArea(face.Surface, face.Area.GetExtent());
                face.GetTriangulation(precision, out GeoPoint[] points, out GeoPoint2D[] uv, out int[] index, out _);
                double error = (TriangulatedArea(points, index) / expected - 1.0) * 100.0;
                Assert.IsTrue(Math.Abs(error) < bound, $"{name}/{form} at {relativePrecision}: the area is off by {error:F3} %, {index.Length / 3} triangles");
                // the triangles cover the face exactly once
                Assert.AreEqual(face.Area.Area, AreaInParameterSpace(uv, index, $"{name}/{form}"), 1e-9, $"{name}/{form}: area in the parameter space");
            }
        }

        /// <summary>
        /// The strips do not make slivers without end: the number of triangles stays in the order of what a sphere of this
        /// size needs (6100 at a thousandth, 128000 at a ten-thousandth). The band is the worst case, its normal turns by
        /// almost 180 degrees: 490, 3192 and 24824 triangles.
        /// </summary>
        [TestMethod]
        [DataRow("band", 1e-2, 1000)]
        [DataRow("band", 1e-3, 6000)]
        [DataRow("band", 1e-4, 50000)]
        [DataRow("wave", 1e-3, 1500)]
        [DataRow("ellipse", 1e-3, 1500)]
        [DataRow("skew", 1e-3, 600)]
        public void NumberOfTrianglesOfATwistedFace(string name, double relativePrecision, int maximum)
        {
            foreach (string form in forms)
            {
                Face face = MakeFace(name, form);
                face.GetTriangulation(relativePrecision * face.GetExtent(0.0).Size, out _, out _, out int[] index, out _);
                Assert.IsTrue(index.Length / 3 < maximum, $"{name}/{form} at {relativePrecision}: {index.Length / 3} triangles");
            }
        }

        /// <summary>
        /// A face without twist is not cut: developable surfaces, the only ones a sheet metal part can have, triangulate
        /// exactly as before.
        /// </summary>
        [TestMethod]
        [DataRow("cone")]
        [DataRow("cylinder")]
        public void ADevelopableFaceIsNotCut(string name)
        {
            foreach (string form in forms)
            {
                Face face = MakeFace(name, form);
                BoundingRect ext = face.Area.GetExtent();
                GeoPoint2D[][] outline = { new[] { new GeoPoint2D(ext.Left, ext.Bottom), new GeoPoint2D(ext.Right, ext.Bottom), new GeoPoint2D(ext.Right, ext.Top), new GeoPoint2D(ext.Left, ext.Top) } };
                foreach (double relativePrecision in new[] { 1e-2, 1e-4, 1e-6 })
                {
                    Assert.IsNull(RuledFaceStrips.Split(outline, face.Surface, relativePrecision * face.GetExtent(0.0).Size), $"{name}/{form} at {relativePrecision}");
                }
            }
        }

        /// <summary>Surfaces that are not ruled are not looked at.</summary>
        [TestMethod]
        public void OtherSurfacesAreNotCut()
        {
            GeoPoint2D[][] outline = { new[] { new GeoPoint2D(0.1, 0.1), new GeoPoint2D(1, 0.1), new GeoPoint2D(1, 1), new GeoPoint2D(0.1, 1) } };
            foreach (Solid solid in new[] { Make3D.MakeSphere(GeoPoint.Origin, 40), Make3D.MakeTorus(GeoPoint.Origin, GeoVector.ZAxis, 50, 20),
                Make3D.MakeCylinder(GeoPoint.Origin, 20 * GeoVector.XAxis, 50 * GeoVector.ZAxis), Make3D.MakeCone(GeoPoint.Origin, GeoVector.XAxis, 50 * GeoVector.ZAxis, 30, 10) })
            {
                foreach (Face face in solid.Shells[0].Faces)
                {
                    Assert.IsNull(RuledFaceStrips.Split(outline, face.Surface, 1e-3), face.Surface.GetType().Name);
                }
            }
        }

        /// <summary>
        /// A face with a hole and a notch: each strip is a region with the part of the outline, the cuts and the holes that
        /// lie in it, and together the regions are the face. A hole that a cut crosses becomes part of the outlines.
        /// </summary>
        [TestMethod]
        [DataRow("ruled")]
        [DataRow("nurbs31")]
        [DataRow("nurbs13")]
        public void StripsOfAFaceWithHoles(string form)
        {
            Face face = MakeFace("band", form);
            bool ruledInV = form != "nurbs13";
            GeoPoint2D at(double across, double along) => ruledInV ? new GeoPoint2D(across, along) : new GeoPoint2D(along, across);
            GeoPoint2D[] loop(params GeoPoint2D[] points)
            {   // exchanging u and v mirrors the polygon
                if (!ruledInV) Array.Reverse(points);
                return points;
            }
            // the outline has a notch from above, between 0.4 and 0.5 across, down to 0.3 along the rulings
            GeoPoint2D[] outline = loop(at(0, 0), at(1, 0), at(1, 1), at(0.5, 1), at(0.5, 0.3), at(0.4, 0.3), at(0.4, 1), at(0, 1));
            GeoPoint2D[] tallHole = loop(at(0.7, 0.9), at(0.8, 0.9), at(0.8, 0.1), at(0.7, 0.1)); // crossed by all cuts
            GeoPoint2D[] smallHole = loop(at(0.1, 0.501), at(0.1005, 0.501), at(0.1005, 0.5005), at(0.1, 0.5005)); // inside a strip, or moves a cut
            double expected = Math.Abs(GeoPoint2D.Area(outline)) - Math.Abs(GeoPoint2D.Area(tallHole)) - Math.Abs(GeoPoint2D.Area(smallHole));
            GeoPoint2D[][][] regions = RuledFaceStrips.Split(new[] { outline, tallHole, smallHole }, face.Surface, 1e-3 * face.GetExtent(0.0).Size);
            Assert.IsNotNull(regions);
            Assert.IsTrue(regions.Length > 10, $"{regions.Length} regions");
            double sum = 0.0;
            int holes = 0;
            foreach (GeoPoint2D[][] region in regions)
            {
                Assert.IsTrue(GeoPoint2D.Area(region[0]) > 0.0, "the outline of a region is counterclockwise");
                sum += GeoPoint2D.Area(region[0]);
                for (int i = 1; i < region.Length; i++)
                {
                    Assert.AreSame(smallHole, region[i], "only the small hole stays a hole");
                    sum -= Math.Abs(GeoPoint2D.Area(region[i]));
                    ++holes;
                }
            }
            Assert.AreEqual(1, holes);
            Assert.AreEqual(expected, sum, 1e-9);
        }

        /// <summary>
        /// A solid with twisted faces that are trimmed by a boolean operation: a square ruled to a turned square, with a
        /// cylinder through two of its sides. The triangles of every face cover it exactly once, and the area converges:
        /// 27583 with a precision of 1e-5 of the size.
        /// </summary>
        [TestMethod]
        public void TrimmedTwistedFaces()
        {
            Solid[] cut = TrimmedPrism();
            Assert.AreEqual(1, cut.Length);
            double area = 0.0;
            int twisted = 0;
            foreach (Face face in cut[0].Shells[0].Faces)
            {
                face.GetTriangulation(0.1, out GeoPoint[] points, out GeoPoint2D[] uv, out int[] index, out _);
                area += TriangulatedArea(points, index);
                if (face.Surface is RuledSurface)
                {
                    ++twisted;
                    Assert.AreEqual(face.Area.Area, AreaInParameterSpace(uv, index, "twisted face"), 1e-3 * face.Area.Area, "area in the parameter space");
                }
            }
            Assert.AreEqual(4, twisted);
            Assert.AreEqual(27583.0, area, 0.002 * 27583.0, "area of the solid");
            Assert.AreEqual(214674.75, cut[0].Volume(0.1), 0.1, "volume of the solid");
        }

        /// <summary>A square ruled to a turned square, with a cylinder through two of its sides.</summary>
        private static Solid[] TrimmedPrism()
        {
            GeoObject.Path square(double z, double angle)
            {
                GeoPoint[] p = new GeoPoint[4];
                for (int i = 0; i < 4; i++) p[i] = new GeoPoint(40 * Math.Cos(angle + i * Math.PI / 2), 40 * Math.Sin(angle + i * Math.PI / 2), z);
                ICurve[] lines = new ICurve[4];
                for (int i = 0; i < 4; i++) lines[i] = Line.MakeLine(p[i], p[(i + 1) % 4]);
                GeoObject.Path path = GeoObject.Path.Construct();
                path.Set(lines);
                return path;
            }
            Solid prism = Make3D.MakeRuledSolid(square(0, 0), square(80, 1.0), null);
            Solid cylinder = Make3D.MakeCylinder(new GeoPoint(-100, 3, 40), 12 * GeoVector.YAxis, 200 * GeoVector.XAxis);
            Solid[] cut = Solid.Subtract(prism, cylinder);
            Assert.AreEqual(1, cut.Length);
            return cut;
        }

        /// <summary>
        /// The same for <see cref="Face.GetSimpleTriangulation"/>, the triangulation of the WebGL export, which had the same
        /// errors, at a hundredth and a thousandth of the size: band 45.8 % and 8.7 %, wave 7.9 % and 4.9 %, ellipse 10.0 % and
        /// 8.5 %, skew lines 7.8 % and 5.1 %. Now: band -2.7 % and -0.24 %, wave 0.94 % and 0.10 %, ellipse 0.46 % and 0.02 %,
        /// skew lines 1.1 % and 0.25 %.
        /// </summary>
        [TestMethod]
        [DataRow("band", 1e-2, 3.0)]
        [DataRow("band", 1e-3, 0.5)]
        [DataRow("wave", 1e-2, 3.0)]
        [DataRow("wave", 1e-3, 0.5)]
        [DataRow("ellipse", 1e-2, 3.0)]
        [DataRow("ellipse", 1e-3, 0.5)]
        [DataRow("skew", 1e-2, 3.0)]
        [DataRow("skew", 1e-3, 0.5)]
        public void AreaOfATwistedFaceInTheSimpleTriangulation(string name, double relativePrecision, double bound)
        {
            foreach (string form in forms)
            {
                Face face = MakeFace(name, form);
                double precision = relativePrecision * face.GetExtent(0.0).Size;
                double expected = IntegratedArea(face.Surface, face.Area.GetExtent());
                face.GetSimpleTriangulation(precision, false, out GeoPoint[] points, out GeoPoint2D[] uv, out int[] index, out _);
                double error = (TriangulatedArea(points, index) / expected - 1.0) * 100.0;
                Assert.IsTrue(Math.Abs(error) < bound, $"{name}/{form} at {relativePrecision}: the area is off by {error:F3} %, {index.Length / 3} triangles");
                Assert.AreEqual(face.Area.Area, AreaInParameterSpace(uv, index, $"{name}/{form}"), 1e-9, $"{name}/{form}: area in the parameter space");
            }
        }

        /// <summary>
        /// Checks what <see cref="Face.GetSimpleTriangulation"/> promises, also for a face that is cut into strips: the points
        /// of the boundary polygons come first, unchanged and in their order (they are what the triangulation without inner
        /// points returns), all points are on the surface, and the triangles are one connected mesh: an edge inside the face
        /// belongs to two triangles, in opposite directions, and an edge of a single triangle lies on a boundary polygon.
        /// </summary>
        internal static void AssertSimpleTriangulationKeepsThePolygons(Face face, double precision, string what)
        {
            face.GetSimpleTriangulation(precision, true, out GeoPoint[] polygonPoints, out GeoPoint2D[] polygonUv, out _, out int[] polygonLoops);
            face.GetSimpleTriangulation(precision, false, out GeoPoint[] points, out GeoPoint2D[] uv, out int[] index, out int[] loops);
            CollectionAssert.AreEqual(polygonLoops, loops, $"{what}: the loops");
            Assert.AreEqual(points.Length, uv.Length, what);
            Assert.IsTrue(points.Length >= polygonPoints.Length, what);
            Assert.AreEqual(polygonPoints.Length, loops[loops.Length - 1], $"{what}: without inner points there are only the points of the polygons");
            for (int i = 0; i < polygonPoints.Length; i++)
            {
                Assert.IsTrue(polygonUv[i].x == uv[i].x && polygonUv[i].y == uv[i].y, $"{what}: point {i} of the polygons in the parameter space");
                Assert.IsTrue(polygonPoints[i].x == points[i].x && polygonPoints[i].y == points[i].y && polygonPoints[i].z == points[i].z, $"{what}: point {i} of the polygons");
            }
            bool[] used = new bool[points.Length];
            Dictionary<(int, int), int> edges = new Dictionary<(int, int), int>();
            for (int i = 0; i < index.Length; i += 3)
            {
                for (int j = 0; j < 3; j++)
                {
                    (int, int) edge = (index[i + j], index[i + (j + 1) % 3]);
                    used[edge.Item1] = true;
                    Assert.IsFalse(edges.ContainsKey(edge), $"{what}: the edge {edge} belongs to two triangles in the same direction");
                    edges[edge] = i / 3;
                }
            }
            for (int i = 0; i < points.Length; i++)
            {
                Assert.IsTrue(used[i], $"{what}: point {i} belongs to no triangle");
                Assert.IsTrue((face.Surface.PointAt(uv[i]) | points[i]) < 1e-9, $"{what}: point {i} is not on the surface");
            }
            // the segments of the boundary polygons
            List<(GeoPoint2D, GeoPoint2D)> segments = new List<(GeoPoint2D, GeoPoint2D)>();
            for (int i = 0; i < loops.Length; i++)
            {
                int first = i == 0 ? 0 : loops[i - 1];
                for (int j = first; j < loops[i]; j++) segments.Add((uv[j], uv[j + 1 < loops[i] ? j + 1 : first]));
            }
            BoundingRect ext = new BoundingRect(uv);
            double tolerance = 1e-9 * (ext.Width + ext.Height);
            double distance(GeoPoint2D p, (GeoPoint2D, GeoPoint2D) segment)
            {
                GeoVector2D dir = segment.Item2 - segment.Item1;
                double t = Math.Max(0.0, Math.Min(1.0, ((p - segment.Item1) * dir) / (dir * dir)));
                return p | (segment.Item1 + t * dir);
            }
            int open = 0;
            foreach ((int, int) edge in edges.Keys)
            {
                if (edges.ContainsKey((edge.Item2, edge.Item1))) continue;
                ++open;
                bool onPolygon = false;
                foreach ((GeoPoint2D, GeoPoint2D) segment in segments)
                {
                    if (distance(uv[edge.Item1], segment) < tolerance && distance(uv[edge.Item2], segment) < tolerance)
                    {
                        onPolygon = true;
                        break;
                    }
                }
                Assert.IsTrue(onPolygon, $"{what}: the edge {edge} belongs to one triangle only and is not on a boundary polygon");
            }
            Assert.IsTrue(open >= polygonPoints.Length, $"{what}: {open} edges on the boundary of {polygonPoints.Length} points");
        }

        /// <summary>
        /// <see cref="Face.GetSimpleTriangulation"/> cuts a twisted face into strips as well, and keeps its promise: the
        /// points of the outline come first and unchanged, what the cuts add follows them. Without inner points
        /// (noInnerPoints) the polygons are triangulated as they are, also for a twisted face.
        /// </summary>
        [TestMethod]
        [DataRow("band", 1e-2)]
        [DataRow("band", 1e-3)]
        [DataRow("wave", 1e-3)]
        [DataRow("ellipse", 1e-3)]
        [DataRow("skew", 1e-3)]
        [DataRow("cone", 1e-3)]
        [DataRow("cylinder", 1e-3)]
        public void SimpleTriangulationKeepsTheOutlineFirst(string name, double relativePrecision)
        {
            foreach (string form in forms)
            {
                Face face = MakeFace(name, form);
                double precision = relativePrecision * face.GetExtent(0.0).Size;
                AssertSimpleTriangulationKeepsThePolygons(face, precision, $"{name}/{form}");
                // without inner points nothing is added
                face.GetSimpleTriangulation(precision, true, out GeoPoint[] points, out _, out int[] index, out int[] loops);
                Assert.AreEqual(1, loops.Length);
                Assert.AreEqual(points.Length, loops[0]);
                Assert.AreEqual(points.Length - 2, index.Length / 3);
                bool twisted = name != "cone" && name != "cylinder";
                face.GetSimpleTriangulation(precision, false, out GeoPoint[] all, out _, out _, out _);
                if (twisted) Assert.IsTrue(all.Length > 2 * points.Length, $"{name}/{form}: {all.Length} points of which {points.Length} are on the outline: not cut");
            }
        }

        /// <summary>
        /// The simple triangulation of the trimmed twisted faces of <see cref="TrimmedTwistedFaces"/>, which have holes or
        /// notches from the cylinder: the same area, and the points of the outline and of the holes first.
        /// </summary>
        [TestMethod]
        public void SimpleTriangulationOfTrimmedTwistedFaces()
        {
            Solid[] cut = TrimmedPrism();
            double area = 0.0;
            foreach (Face face in cut[0].Shells[0].Faces)
            {
                face.GetSimpleTriangulation(0.1, false, out GeoPoint[] points, out GeoPoint2D[] uv, out int[] index, out _);
                area += TriangulatedArea(points, index);
                if (face.Surface is RuledSurface)
                {
                    Assert.AreEqual(face.Area.Area, AreaInParameterSpace(uv, index, "twisted face"), 1e-3 * face.Area.Area, "area in the parameter space");
                    AssertSimpleTriangulationKeepsThePolygons(face, 0.1, "twisted face");
                }
            }
            Assert.AreEqual(27583.0, area, 0.002 * 27583.0, "area of the solid");
        }
    }
}
