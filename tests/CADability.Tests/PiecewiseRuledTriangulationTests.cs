using CADability.Curve2D;
using CADability.GeoObject;
using CADability.Shapes;

namespace CADability.Tests
{
    /// <summary>
    /// The triangulation of faces whose rulings are straight piece by piece, the two cases
    /// <see cref="TwistedSurfaceTriangulationTests"/> left open: a polyline or a path of lines that is turned about an axis
    /// (<see cref="SurfaceOfRevolution"/>) or moved along a helix or another curve (<see cref="HelicalSweepSurface"/>,
    /// <see cref="HelicalSurface"/>, <see cref="SweptCurveSurface"/>), which was not taken as straight at all, and a
    /// <see cref="NurbsSurface"/> that is linear in both directions, whose kinks were followed in one direction only.
    /// Each straight piece is cut into strips like a line (<see cref="RuledFaceStrips"/>), and the face is cut exactly
    /// along every kink.
    /// </summary>
    [TestClass]
    public class PiecewiseRuledTriangulationTests
    {
        /// <summary>The points as a <see cref="Polyline"/> ("polyline") or as a <see cref="GeoObject.Path"/> of lines ("path").</summary>
        private static ICurve Pieces(string kind, params GeoPoint[] p)
        {
            if (kind == "polyline")
            {
                Polyline polyline = Polyline.Construct();
                polyline.SetPoints(p, false);
                return polyline;
            }
            ICurve[] lines = new ICurve[p.Length - 1];
            for (int i = 0; i < lines.Length; i++) lines[i] = Line.TwoPoints(p[i], p[i + 1]);
            GeoObject.Path path = GeoObject.Path.Construct();
            path.Set(lines);
            return path;
        }

        /// <summary>The curve turned by half a turn about the z-axis. v runs along the curve by its parameter, not from 0 to 1.</summary>
        private static Face Revolved(ICurve curve)
        {
            SurfaceOfRevolution surface = new SurfaceOfRevolution(curve, GeoPoint.Origin, GeoVector.ZAxis);
            return Face.MakeFace(surface, new BoundingRect(0, curve.PositionToParameter(0.0), Math.PI, curve.PositionToParameter(1.0)));
        }

        /// <summary>A NURBS surface of degree 1 in both directions with the given poles, on the unit square.</summary>
        private static Face Bilinear(int nu, int nv, Func<int, int, GeoPoint> pole)
        {
            GeoPoint[,] poles = new GeoPoint[nu, nv];
            for (int i = 0; i < nu; i++)
            {
                for (int j = 0; j < nv; j++) poles[i, j] = pole(i, j);
            }
            double[] knots(int n)
            {
                double[] res = new double[n];
                for (int i = 0; i < n; i++) res[i] = (double)i / (n - 1);
                return res;
            }
            int[] mults(int n)
            {
                int[] res = new int[n];
                for (int i = 0; i < n; i++) res[i] = (i == 0 || i == n - 1) ? 2 : 1;
                return res;
            }
            NurbsSurface surface = new NurbsSurface(poles, null, knots(nu), knots(nv), mults(nu), mults(nv), 1, 1, false, false);
            return Face.MakeFace(surface, new BoundingRect(0, 0, 1, 1));
        }

        /// <summary>
        /// The faces of the tests. The name ends with the kind of the curve ("Polyline" or "Path") where there is one.
        /// </summary>
        private static Face MakeFace(string name)
        {
            string kind = name.EndsWith("Polyline") ? "polyline" : "path";
            Axis zAxis = new Axis(GeoPoint.Origin, GeoVector.ZAxis);
            if (name.EndsWith("Polyline")) name = name.Substring(0, name.Length - 8);
            else if (name.EndsWith("Path")) name = name.Substring(0, name.Length - 4);
            switch (name)
            {
                case "revolvedCones": // two cones: a kink, no twist
                    return Revolved(Pieces(kind, new GeoPoint(52, 0, 0), new GeoPoint(40, 0, 5), new GeoPoint(52, 0, 10)));
                case "hyperboloid": // the hyperboloid of TwistedSurfaceTriangulationTests, its line in two pieces: twist, no kink
                    return Revolved(Pieces(kind, new GeoPoint(30, -50, -40), new GeoPoint(30, 0, 0), new GeoPoint(30, 50, 40)));
                case "hyperboloidBent": // two lines skew to the axis: twist and a kink
                    return Revolved(Pieces(kind, new GeoPoint(30, -50, -40), new GeoPoint(30, 0, 0), new GeoPoint(60, 50, 40)));
                case "helicoidBent": // a helicoid through the axis that bends upward there, half a turn with a pitch of 40; on the axis the two pieces have the same normal
                    return Face.MakeFace(new HelicalSweepSurface(Pieces(kind, new GeoPoint(-50, 0, 0), new GeoPoint(0, 0, 0), new GeoPoint(50, 0, 20)), 40, zAxis), new BoundingRect(0, 0, 1, Math.PI));
                case "helicoidStraight": // the same without the bend: a straight curve in two pieces whose inner vertex lies on the axis
                    return Face.MakeFace(new HelicalSweepSurface(Pieces(kind, new GeoPoint(-50, 0, 0), new GeoPoint(0, 0, 0), new GeoPoint(50, 0, 0)), 40, zAxis), new BoundingRect(0, 0, 1, Math.PI));
                case "thread": // a triangular thread: one turn of a HelicalSurface
                    return Face.MakeFace(new HelicalSurface(Pieces(kind, new GeoPoint(5, 0, 0), new GeoPoint(30, 0, 10), new GeoPoint(50, 0, 0)), GeoPoint.Origin, GeoVector.ZAxis, 40, 0, 1), new BoundingRect(0, 0, 2 * Math.PI, 1));
                case "helicalSteep": // helicalSurfaceSteep of TwistedSurfaceTriangulationTests, its line in two pieces
                    return Face.MakeFace(new HelicalSurface(Pieces(kind, new GeoPoint(2, 0, 0), new GeoPoint(25, 0, 0), new GeoPoint(50, 0, 0)), GeoPoint.Origin, GeoVector.ZAxis, 400, 0, 1), new BoundingRect(0, 0, Math.PI / 2, 1));
                case "groove": // a V profile moved along a quarter circle
                    {
                        Ellipse arc = Ellipse.Construct();
                        arc.SetArcPlaneCenterRadiusAngles(Plane.XYPlane, GeoPoint.Origin, 100, 0, Math.PI / 2);
                        return Face.MakeFace(new SweptCurveSurface(Pieces(kind, new GeoPoint(90, 0, 10), new GeoPoint(100, 0, 0), new GeoPoint(110, 0, 10)), arc), new BoundingRect(0, 0, 1, 1));
                    }
                // NURBS surfaces of degree (1, 1)
                case "ridgeU": // a roof with its ridge along v at u = 0.5: two planes
                    return Bilinear(3, 3, (i, j) => new GeoPoint(50 * i, 50 * j, i == 1 ? 20 : 0));
                case "ridgeV": // the same with the ridge along u
                    return Bilinear(3, 3, (i, j) => new GeoPoint(50 * i, 50 * j, j == 1 ? 20 : 0));
                case "tent": // four planes that meet in the middle, kinks in both directions
                    return Bilinear(3, 3, (i, j) => new GeoPoint(50 * i, 50 * j, 20 * (2 - Math.Abs(i - 1) - Math.Abs(j - 1))));
                case "prismCones": // two cones over half of an octagon: five rows of poles in u, kinks between the sides and between the cones
                    return Bilinear(5, 3, (i, j) => new GeoPoint((j == 1 ? 40 : 52) * Math.Cos(Math.PI * i / 4), (j == 1 ? 40 : 52) * Math.Sin(Math.PI * i / 4), 5 * j));
                case "prismConesTransposed": // the same with u and v exchanged
                    return Bilinear(3, 5, (j, i) => new GeoPoint((j == 1 ? 40 : 52) * Math.Cos(Math.PI * i / 4), (j == 1 ? 40 : 52) * Math.Sin(Math.PI * i / 4), 5 * j));
                case "eggbox": // every patch is twisted, and there is a kink at every knot
                    return Bilinear(5, 5, (i, j) => new GeoPoint(25 * i, 25 * j, (i + j) % 2 == 0 ? 0 : 15));
                case "twistedPrism": // three rows of half a dodecagon, each turned against the one before: twisted patches, kinks in both directions
                    return Bilinear(7, 3, (i, j) => new GeoPoint(52 * Math.Cos(Math.PI * i / 6 + 0.6 * j), 52 * Math.Sin(Math.PI * i / 6 + 0.6 * j), 2.5 * j));
                case "twistedPrismTransposed":
                    return Bilinear(3, 7, (j, i) => new GeoPoint(52 * Math.Cos(Math.PI * i / 6 + 0.6 * j), 52 * Math.Sin(Math.PI * i / 6 + 0.6 * j), 2.5 * j));
                // without twist and without kink
                case "revolvedCone": // a line in a plane with the axis, in two pieces
                    return Revolved(Pieces(kind, new GeoPoint(20, 0, 0), new GeoPoint(30, 0, 25), new GeoPoint(40, 0, 50)));
                case "revolvedCylinder":
                    return Revolved(Pieces(kind, new GeoPoint(30, 0, 0), new GeoPoint(30, 0, 20), new GeoPoint(30, 0, 50)));
                case "helicalCylinder": // a line parallel to the axis, in two pieces
                    return Face.MakeFace(new HelicalSurface(Pieces(kind, new GeoPoint(30, 0, 0), new GeoPoint(30, 0, 4), new GeoPoint(30, 0, 10)), GeoPoint.Origin, GeoVector.ZAxis, 40, 0, 1), new BoundingRect(0, 0, Math.PI, 1));
                case "plane": // a plane with 3 x 4 poles
                    return Bilinear(3, 4, (i, j) => new GeoPoint(50 * i, 30 * j, 10 * i + 5 * j));
                default:
                    throw new ArgumentException(name);
            }
        }

        /// <summary>
        /// The area of the surface over <paramref name="domain"/>, from the points of a grid alone: some of these surfaces
        /// have derivatives that do not belong to their points (the length of <see cref="GeoObject.Path.DirectionAt"/>),
        /// which is nothing a triangulation depends on. The grid has 600 cells in each direction, so that the kinks of
        /// the surfaces of these tests lie on its lines.
        /// </summary>
        private static double AreaOfTheGrid(ISurface surface, BoundingRect domain)
        {
            const int n = 600;
            double sum = 0.0;
            GeoPoint[] previous = new GeoPoint[n + 1], current = new GeoPoint[n + 1];
            for (int i = 0; i <= n; i++)
            {
                for (int j = 0; j <= n; j++) current[j] = surface.PointAt(new GeoPoint2D(domain.Left + i * domain.Width / n, domain.Bottom + j * domain.Height / n));
                if (i > 0)
                {
                    for (int j = 0; j < n; j++) sum += ((current[j + 1] - previous[j]) ^ (current[j] - previous[j + 1])).Length / 2.0;
                }
                (previous, current) = (current, previous);
            }
            return sum;
        }

        /// <summary>
        /// The triangulated area is within <paramref name="bound"/> (in percent) of the area of the surface, in
        /// <see cref="Face.GetTriangulation(double, out GeoPoint[], out GeoPoint2D[], out int[], out BoundingBox)"/> and in
        /// <see cref="Face.GetSimpleTriangulation"/>. <paramref name="before"/> is the error before these faces were cut.
        /// </summary>
        [TestMethod]
        // a polyline or a path that is turned about an axis
        [DataRow("revolvedConesPolyline", 1e-2, 5.0, -8.7)] // now -3.9 %, the error of the half circles
        [DataRow("revolvedConesPolyline", 1e-3, 1.0, 1.4)] // -0.67 %
        [DataRow("revolvedConesPath", 1e-2, 5.0, -8.7)]
        [DataRow("revolvedConesPath", 1e-3, 1.0, 1.4)]
        [DataRow("hyperboloidPolyline", 1e-3, 0.5, 9.5)] // -0.28 %, as for a single line
        [DataRow("hyperboloidPolyline", 1e-4, 0.1, 6.5)] // -0.03 %
        [DataRow("hyperboloidPath", 1e-3, 0.5, 9.5)]
        [DataRow("hyperboloidPath", 1e-4, 0.1, 6.5)]
        // moved along a helix
        [DataRow("helicoidBentPath", 1e-2, 1.0, 6.2)] // -0.13 %
        [DataRow("helicoidBentPath", 1e-3, 0.5, 4.2)] // 0.06 %
        [DataRow("helicoidBentPath", 1e-4, 0.1, 1.5)] // -0.02 %
        [DataRow("helicoidBentPolyline", 1e-2, 3.0, 6.2)] // 1.2 %
        [DataRow("helicoidBentPolyline", 1e-3, 0.5, 4.2)] // 0.11 %
        [DataRow("threadPath", 1e-2, 3.0, -5.9)] // -1.5 %
        [DataRow("threadPath", 1e-3, 1.0, 3.4)] // -0.37 %
        [DataRow("threadPath", 1e-4, 0.1, 5.2)] // -0.01 %
        // as a polyline (a Polyline2D inside): PositionOf failed while Polyline2D.DirectionAt was not the derivative, and half of the face was missing
        [DataRow("threadPolyline", 1e-2, 3.0, -4.1)] // -1.5 %
        [DataRow("threadPolyline", 1e-3, 1.0, -6.6)] // -0.39 %
        [DataRow("threadPolyline", 1e-4, 0.1, -22.5)] // -0.03 %
        [DataRow("helicalSteepPolyline", 1e-2, 3.0, -43.0)] // 1.0 %
        [DataRow("helicalSteepPolyline", 1e-3, 0.5, -46.2)] // 0.28 %
        [DataRow("helicalSteepPolyline", 1e-4, 0.1, -47.3)] // 0.02 %
        [DataRow("helicalSteepPath", 1e-2, 3.0, 4.1)] // 1.0 %, as for a single line
        [DataRow("helicalSteepPath", 1e-3, 0.5, 0.90)] // 0.28 %
        [DataRow("helicalSteepPath", 1e-4, 0.1, 0.18)] // 0.02 %
        // moved along a curve
        [DataRow("groovePath", 1e-2, 2.0, -5.5)] // -0.64 %
        // linear in both directions
        [DataRow("ridgeU", 1e-2, 0.01, -2.4)] // exact now, the surface consists of planes
        [DataRow("ridgeU", 1e-3, 0.01, -1.0)]
        [DataRow("ridgeU", 1e-4, 0.01, 0.50)]
        [DataRow("tent", 1e-2, 0.01, -0.23)]
        [DataRow("tent", 1e-3, 0.01, -0.23)]
        [DataRow("prismCones", 1e-3, 0.01, 0.27)]
        [DataRow("prismConesTransposed", 1e-2, 0.01, -2.5)]
        [DataRow("prismConesTransposed", 1e-3, 0.01, -2.5)]
        [DataRow("prismConesTransposed", 1e-4, 0.01, -2.5)]
        [DataRow("eggbox", 1e-4, 0.3, 0.73)] // 0.11 %
        [DataRow("twistedPrism", 1e-3, 1.0, 3.6)] // 0.20 %
        [DataRow("twistedPrismTransposed", 1e-3, 1.0, 2.9)] // 0.39 %
        public void AreaOfAFaceWithStraightPieces(string name, double relativePrecision, double bound, double before)
        {
            Assert.IsTrue(Math.Abs(before) > bound, "the bound tells the old triangulation from the new one");
            Face face = MakeFace(name);
            double precision = relativePrecision * face.GetExtent(0.0).Size;
            double expected = AreaOfTheGrid(face.Surface, face.Area.GetExtent());
            face.GetTriangulation(precision, out GeoPoint[] points, out GeoPoint2D[] uv, out int[] index, out _);
            double error = (RuledFaceTriangulationTests.TriangulatedArea(points, index) / expected - 1.0) * 100.0;
            Assert.IsTrue(Math.Abs(error) < bound, $"{name} at {relativePrecision}: the area is off by {error:F3} %, {index.Length / 3} triangles");
            // the triangles cover the face exactly once; the points of the edges of a helical surface are not exactly on the border of the face
            Assert.AreEqual(face.Area.Area, RuledFaceTriangulationTests.AreaInParameterSpace(uv, index, name), 1e-4 * face.Area.Area, $"{name}: area in the parameter space");

            face = MakeFace(name);
            face.GetSimpleTriangulation(precision, false, out points, out uv, out index, out _);
            error = (RuledFaceTriangulationTests.TriangulatedArea(points, index) / expected - 1.0) * 100.0;
            Assert.IsTrue(Math.Abs(error) < bound, $"{name} at {relativePrecision}, simple triangulation: the area is off by {error:F3} %, {index.Length / 3} triangles");
            Assert.AreEqual(face.Area.Area, RuledFaceTriangulationTests.AreaInParameterSpace(uv, index, name), 1e-4 * face.Area.Area, $"{name}: area in the parameter space, simple triangulation");
        }

        /// <summary>
        /// A polyline gives the same triangles as a path of lines through the same points, where both run alike (in 3d
        /// each segment covers the same part of the position). With <see cref="Polyline.DirectionAt"/> of the end of an
        /// open polyline pointing back to its start, the normals at the end of the face were wrong and a polyline needed
        /// five times as many triangles. A straight polyline through the axis did not return or threw, see
        /// <see cref="PositionOfOnAHelicalSweepSurfaceOfAStraightPolyline"/>.
        /// </summary>
        [TestMethod]
        [Timeout(120000)]
        [DataRow("helicoidBent", 1e-2)]
        [DataRow("helicoidBent", 1e-3)]
        [DataRow("helicoidBent", 1e-4)]
        [DataRow("helicoidStraight", 1e-2)]
        [DataRow("helicoidStraight", 1e-3)]
        [DataRow("groove", 1e-2)]
        [DataRow("groove", 1e-3)]
        [DataRow("groove", 1e-4)]
        public void APolylineIsTriangulatedLikeAPath(string name, double relativePrecision)
        {
            Face polyline = MakeFace(name + "Polyline"), path = MakeFace(name + "Path");
            double precision = relativePrecision * path.GetExtent(0.0).Size;
            double expected = AreaOfTheGrid(path.Surface, path.Area.GetExtent());
            path.GetTriangulation(precision, out GeoPoint[] pathPoints, out _, out int[] pathIndex, out _);
            polyline.GetTriangulation(precision, out GeoPoint[] points, out GeoPoint2D[] uv, out int[] index, out _);
            Assert.AreEqual(pathIndex.Length / 3, index.Length / 3, $"{name} at {relativePrecision}: number of triangles");
            double area = RuledFaceTriangulationTests.TriangulatedArea(points, index);
            Assert.AreEqual(RuledFaceTriangulationTests.TriangulatedArea(pathPoints, pathIndex), area, 1e-9 * expected, $"{name} at {relativePrecision}: area");
            Assert.AreEqual(expected, area, 0.02 * expected, $"{name} at {relativePrecision}: area of the surface");
            Assert.AreEqual(polyline.Area.Area, RuledFaceTriangulationTests.AreaInParameterSpace(uv, index, name), 1e-4 * polyline.Area.Area, $"{name}: area in the parameter space");

            polyline = MakeFace(name + "Polyline");
            path = MakeFace(name + "Path");
            path.GetSimpleTriangulation(precision, false, out pathPoints, out _, out pathIndex, out _);
            polyline.GetSimpleTriangulation(precision, false, out points, out _, out index, out _);
            Assert.AreEqual(pathIndex.Length / 3, index.Length / 3, $"{name} at {relativePrecision}: number of triangles, simple triangulation");
            Assert.AreEqual(RuledFaceTriangulationTests.TriangulatedArea(pathPoints, pathIndex), RuledFaceTriangulationTests.TriangulatedArea(points, index), 1e-9 * expected, $"{name} at {relativePrecision}: area, simple triangulation");
        }

        /// <summary>
        /// <see cref="HelicalSweepSurface.PositionOf"/> finds the points of the surface, also those on the axis, for a curve
        /// that is a straight polyline. It intersects the curve with a cylinder about the axis through the point. This
        /// cylinder had no domain, and a straight polyline (neither planar nor a line for the cylinder) is intersected by
        /// the general method, which needs the hull of the cylinder: without bounds along the axis, it never returned
        /// (later <see cref="Ellipse.StartParameter"/> threw for the parameter that is not finite).
        /// </summary>
        [TestMethod]
        [Timeout(60000)]
        [DataRow("helicoidStraightPolyline")]
        [DataRow("helicoidStraightPath")]
        [DataRow("helicoidBentPolyline")]
        [DataRow("helicoidBentPath")]
        public void PositionOfOnAHelicalSweepSurfaceOfAStraightPolyline(string name)
        {
            ISurface surface = MakeFace(name).Surface;
            for (int i = 0; i <= 8; i++)
            {
                for (int j = 0; j <= 8; j++)
                {
                    GeoPoint2D uv = new GeoPoint2D(i / 8.0, j * Math.PI / 8.0);
                    GeoPoint p = surface.PointAt(uv);
                    GeoPoint2D found = surface.PositionOf(p);
                    Assert.IsTrue((surface.PointAt(found) | p) < 1e-6, $"{name}: the point at {uv} is found at {found}");
                    Assert.AreEqual(uv.x, found.x, 1e-6, $"{name}: u of the point at {uv}");
                    Assert.AreEqual(uv.y, found.y, 1e-6, $"{name}: v of the point at {uv}");
                }
            }
        }

        /// <summary>
        /// No triangle spans a kink: every triangle of a surface that is linear in both directions lies between two knots
        /// in each direction in which the surface has kinks at its knots (<paramref name="polesInU"/> and
        /// <paramref name="polesInV"/> are the numbers of poles there, or 2 for a direction without kinks). Before, the
        /// triangles followed the kinks of one direction only.
        /// </summary>
        [TestMethod]
        [DataRow("ridgeU", 3, 2)]
        [DataRow("ridgeV", 2, 3)]
        [DataRow("tent", 3, 3)]
        [DataRow("prismCones", 5, 3)]
        [DataRow("prismConesTransposed", 3, 5)]
        [DataRow("eggbox", 5, 5)]
        [DataRow("twistedPrism", 7, 2)]
        [DataRow("twistedPrismTransposed", 2, 7)]
        public void NoTriangleSpansAKink(string name, int polesInU, int polesInV)
        {
            foreach (double relativePrecision in new[] { 1e-2, 1e-3 })
            {
                Face face = MakeFace(name);
                face.GetTriangulation(relativePrecision * face.GetExtent(0.0).Size, out _, out GeoPoint2D[] uv, out int[] index, out _);
                for (int i = 0; i < index.Length; i += 3)
                {
                    GeoPoint2D center = new GeoPoint2D((uv[index[i]].x + uv[index[i + 1]].x + uv[index[i + 2]].x) / 3.0, (uv[index[i]].y + uv[index[i + 1]].y + uv[index[i + 2]].y) / 3.0);
                    int patchU = (int)Math.Floor(center.x * (polesInU - 1)), patchV = (int)Math.Floor(center.y * (polesInV - 1));
                    for (int j = 0; j < 3; j++)
                    {
                        GeoPoint2D p = uv[index[i + j]];
                        Assert.IsTrue(p.x * (polesInU - 1) >= patchU - 1e-9 && p.x * (polesInU - 1) <= patchU + 1 + 1e-9
                            && p.y * (polesInV - 1) >= patchV - 1e-9 && p.y * (polesInV - 1) <= patchV + 1 + 1e-9,
                            $"{name} at {relativePrecision}: triangle {i / 3} reaches over a knot");
                    }
                }
            }
        }

        /// <summary>
        /// Surfaces of these kinds without twist and without kink are not cut and triangulate exactly as before: a line in
        /// two pieces turned to a cone or a cylinder, and a plane as a NURBS surface with several linear spans in both
        /// directions.
        /// </summary>
        [TestMethod]
        [DataRow("revolvedConePolyline")]
        [DataRow("revolvedConePath")]
        [DataRow("revolvedCylinderPolyline")]
        [DataRow("revolvedCylinderPath")]
        [DataRow("helicalCylinderPath")]
        [DataRow("helicalCylinderPolyline")]
        [DataRow("plane")]
        public void AFaceWithoutTwistAndKinkIsNotCut(string name)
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
        /// The face is cut exactly at the corners of the curve: the regions are the face, and each of them belongs to one
        /// piece of the curve.
        /// </summary>
        [TestMethod]
        [DataRow("revolvedConesPolyline", true)]
        [DataRow("revolvedConesPath", true)]
        [DataRow("hyperboloidBentPolyline", true)]
        [DataRow("hyperboloidBentPath", true)]
        [DataRow("threadPath", true)]
        [DataRow("groovePath", false)]
        public void TheFaceIsCutAtTheCornerOfTheCurve(string name, bool ruledInV)
        {
            Face face = MakeFace(name);
            BoundingRect ext = face.Area.GetExtent();
            double corner = ruledInV ? (ext.Bottom + ext.Top) / 2.0 : (ext.Left + ext.Right) / 2.0;
            if (name.StartsWith("hyperboloidBent"))
            {   // v is the length along the curve here, and the two pieces are not equally long
                ICurve curve = ((SurfaceOfRevolution)face.Surface).BasisCurve;
                corner = curve.PositionToParameter(0.0) + (curve.PositionToParameter(1.0) - curve.PositionToParameter(0.0)) * 0.5;
                Assert.IsTrue((face.Surface.PointAt(new GeoPoint2D(0.0, corner)) | new GeoPoint(30, 0, 0)) < 1e-9, "the corner of the curve");
            }
            GeoPoint2D[][] outline = { new[] { new GeoPoint2D(ext.Left, ext.Bottom), new GeoPoint2D(ext.Right, ext.Bottom), new GeoPoint2D(ext.Right, ext.Top), new GeoPoint2D(ext.Left, ext.Top) } };
            GeoPoint2D[][][]? regions = RuledFaceStrips.Split(outline, face.Surface, 1e-3 * face.GetExtent(0.0).Size);
            Assert.IsNotNull(regions, name);
            Assert.IsTrue(regions.Length >= 2, name);
            double sum = 0.0;
            foreach (GeoPoint2D[][] region in regions)
            {
                Assert.AreEqual(1, region.Length);
                Assert.IsTrue(GeoPoint2D.Area(region[0]) > 0.0, "the outline of a region is counterclockwise");
                sum += GeoPoint2D.Area(region[0]);
                bool below = false, above = false;
                foreach (GeoPoint2D p in region[0])
                {
                    double along = ruledInV ? p.y : p.x;
                    below |= along < corner - 1e-9 * (ext.Width + ext.Height);
                    above |= along > corner + 1e-9 * (ext.Width + ext.Height);
                }
                Assert.IsFalse(below && above, $"{name}: a region reaches over the corner of the curve");
            }
            Assert.AreEqual(ext.Width * ext.Height, sum, 1e-9 * ext.Width * ext.Height);
        }

        /// <summary>
        /// <see cref="Face.GetSimpleTriangulation"/> keeps its promise for these faces: the points of the outline come first
        /// and unchanged, and the regions are one connected mesh. For a surface that is cut in both directions this needs
        /// the cuts of the two directions to meet in common points.
        /// </summary>
        [TestMethod]
        [DataRow("revolvedConesPolyline", 1e-3)]
        [DataRow("hyperboloidPath", 1e-3)]
        [DataRow("hyperboloidBentPolyline", 1e-2)]
        [DataRow("hyperboloidBentPath", 1e-3)]
        [DataRow("helicoidBentPath", 1e-3)]
        [DataRow("threadPath", 1e-3)]
        [DataRow("groovePath", 1e-3)]
        [DataRow("ridgeU", 1e-3)]
        [DataRow("tent", 1e-3)]
        [DataRow("prismCones", 1e-3)]
        [DataRow("prismConesTransposed", 1e-2)]
        [DataRow("eggbox", 1e-2)]
        [DataRow("eggbox", 1e-3)]
        [DataRow("twistedPrism", 1e-2)]
        [DataRow("twistedPrismTransposed", 1e-2)]
        [DataRow("plane", 1e-3)]
        public void SimpleTriangulationKeepsTheOutlineFirst(string name, double relativePrecision)
        {
            Face face = MakeFace(name);
            RuledFaceTriangulationTests.AssertSimpleTriangulationKeepsThePolygons(face, relativePrecision * face.GetExtent(0.0).Size, name);
        }

        /// <summary>
        /// The regions of a face with holes on a surface that is cut in both directions: a hole inside a patch, a hole
        /// across the crossing of two kinks, and one with corners on the kinks. The regions are the face, each of them lies
        /// within one patch, and every point of the polygons is still there.
        /// </summary>
        [TestMethod]
        [DataRow("tent")]
        [DataRow("eggbox")]
        public void PatchesOfAFaceWithHoles(string name)
        {
            Face face = MakeFace(name);
            int patches = name == "tent" ? 2 : 4; // in each direction
            GeoPoint2D[] outline = { new GeoPoint2D(0, 0), new GeoPoint2D(1, 0), new GeoPoint2D(1, 1), new GeoPoint2D(0.5, 1), new GeoPoint2D(0.45, 0.9), new GeoPoint2D(0, 1) };
            GeoPoint2D[] inside = { new GeoPoint2D(0.05, 0.05), new GeoPoint2D(0.05, 0.15), new GeoPoint2D(0.15, 0.15), new GeoPoint2D(0.15, 0.05) };
            GeoPoint2D[] across = { new GeoPoint2D(0.4, 0.4), new GeoPoint2D(0.4, 0.6), new GeoPoint2D(0.6, 0.6), new GeoPoint2D(0.6, 0.4) };
            GeoPoint2D[] onKinks = { new GeoPoint2D(0.5, 0.2), new GeoPoint2D(0.4, 0.25), new GeoPoint2D(0.5, 0.3), new GeoPoint2D(0.6, 0.25) };
            GeoPoint2D[][] polygons = { outline, inside, across, onKinks };
            double expected = Math.Abs(GeoPoint2D.Area(outline));
            for (int i = 1; i < polygons.Length; i++) expected -= Math.Abs(GeoPoint2D.Area(polygons[i]));
            GeoPoint2D[][][]? regions = RuledFaceStrips.Split(polygons, face.Surface, 1e-3 * face.GetExtent(0.0).Size);
            Assert.IsNotNull(regions);
            HashSet<(double, double)> points = new HashSet<(double, double)>();
            double sum = 0.0;
            foreach (GeoPoint2D[][] region in regions)
            {
                Assert.IsTrue(region[0].Length >= 3);
                Assert.IsTrue(GeoPoint2D.Area(region[0]) > 0.0, "the outline of a region is counterclockwise");
                sum += GeoPoint2D.Area(region[0]);
                BoundingRect ext = BoundingRect.EmptyBoundingRect;
                for (int i = 0; i < region.Length; i++)
                {
                    if (i > 0) sum -= Math.Abs(GeoPoint2D.Area(region[i]));
                    for (int j = 0; j < region[i].Length; j++)
                    {
                        GeoPoint2D p = region[i][j], next = region[i][(j + 1) % region[i].Length];
                        Assert.IsFalse(p.x == next.x && p.y == next.y, "a point is there twice");
                        points.Add((p.x, p.y));
                        ext.MinMax(p);
                    }
                }
                GeoPoint2D center = ext.GetCenter();
                int patchU = (int)Math.Floor(center.x * patches), patchV = (int)Math.Floor(center.y * patches);
                Assert.IsTrue(ext.Left * patches >= patchU - 1e-9 && ext.Right * patches <= patchU + 1 + 1e-9
                    && ext.Bottom * patches >= patchV - 1e-9 && ext.Top * patches <= patchV + 1 + 1e-9, "a region reaches over a kink");
            }
            Assert.AreEqual(expected, sum, 1e-9);
            foreach (GeoPoint2D[] polygon in polygons)
            {
                foreach (GeoPoint2D p in polygon) Assert.IsTrue(points.Contains((p.x, p.y)), $"the point {p} of a polygon is in no region");
            }
        }

        /// <summary>
        /// A face with a round hole across the crossing of the kinks, triangulated: the area is that of the planes (the tent
        /// consists of four), the triangles cover the face once, and the simple triangulation keeps the points of the
        /// polygons first.
        /// </summary>
        [TestMethod]
        public void TrimmedFaceWithAHoleOnTheCrossingOfTheKinks()
        {
            ISurface surface = MakeFace("tent").Surface;
            GeoPoint2D center = new GeoPoint2D(0.5, 0.5);
            const double radius = 0.3;
            SimpleShape shape = new SimpleShape(Border.MakeRectangle(0, 1, 0, 1), Border.MakeCircle(center, radius));
            Face face = Face.MakeFace(surface.Clone(), shape);
            Assert.AreEqual(1, face.HoleCount);
            // every patch is a plane with the same slope: the area in space is the area in the parameter space times a factor
            surface.DerivativeAt(new GeoPoint2D(0.25, 0.25), out _, out GeoVector du, out GeoVector dv);
            double factor = (du ^ dv).Length;
            double precision = 1e-3 * face.GetExtent(0.0).Size;
            face.GetTriangulation(precision, out GeoPoint[] points, out GeoPoint2D[] uv, out int[] index, out _);
            double inParameterSpace = RuledFaceTriangulationTests.AreaInParameterSpace(uv, index, "tent");
            Assert.AreEqual(face.Area.Area, inParameterSpace, 0.01 * face.Area.Area, "area in the parameter space");
            Assert.AreEqual(inParameterSpace * factor, RuledFaceTriangulationTests.TriangulatedArea(points, index), 1e-6 * inParameterSpace * factor, "the triangles lie in the planes");
            face.GetSimpleTriangulation(precision, false, out points, out uv, out index, out _);
            Assert.AreEqual(inParameterSpace, RuledFaceTriangulationTests.AreaInParameterSpace(uv, index, "tent"), 1e-9, "area in the parameter space, simple triangulation");
            Assert.AreEqual(inParameterSpace * factor, RuledFaceTriangulationTests.TriangulatedArea(points, index), 1e-6 * inParameterSpace * factor, "the triangles lie in the planes, simple triangulation");
            RuledFaceTriangulationTests.AssertSimpleTriangulationKeepsThePolygons(face, precision, "tent");
        }

        /// <summary>
        /// The positions at which a curve of straight pieces has its corners, as <see cref="ICurve.PointAt"/> and
        /// <see cref="ICurve2D.PointAt"/> count them: by the number of the segment in 3d, by the length in a
        /// <see cref="Polyline2D"/>.
        /// </summary>
        [TestMethod]
        public void CornersOfACurveOfStraightPieces()
        {
            GeoPoint a = new GeoPoint(0, 0, 0), b = new GeoPoint(10, 0, 0), c = new GeoPoint(10, 30, 0), d = new GeoPoint(0, 30, 5);
            Assert.IsTrue(RuledFaceStrips.StraightPieces(Line.TwoPoints(a, b), out double[] corners));
            Assert.IsNull(corners);

            ICurve polyline = Pieces("polyline", a, b, c, d);
            Assert.IsTrue(RuledFaceStrips.StraightPieces(polyline, out corners));
            CollectionAssert.AreEqual(new[] { 1.0 / 3.0, 2.0 / 3.0 }, corners);
            Assert.IsTrue((polyline.PointAt(corners[0]) | b) < 1e-12 && (polyline.PointAt(corners[1]) | c) < 1e-12);

            Polyline closed = Polyline.Construct();
            closed.SetPoints(new[] { a, b, c, d }, true);
            Assert.IsTrue(RuledFaceStrips.StraightPieces(closed, out corners));
            Assert.AreEqual(3, corners.Length);
            for (int i = 0; i < 3; i++) Assert.IsTrue((closed.PointAt(corners[i]) | new[] { b, c, d }[i]) < 1e-12, $"corner {i} of the closed polyline");

            // a path of a line and a polyline: the two curves cover one half of the position each
            GeoObject.Path path = GeoObject.Path.Construct();
            path.Set(new ICurve[] { Line.TwoPoints(d, a), Pieces("polyline", a, b, c, d) });
            Assert.AreEqual(2, path.CurveCount);
            Assert.IsTrue(RuledFaceStrips.StraightPieces(path, out corners));
            Assert.AreEqual(3, corners.Length);
            for (int i = 0; i < 3; i++) Assert.IsTrue((path.PointAt(corners[i]) | new[] { a, b, c }[i]) < 1e-12, $"corner {i} of the path");

            // a path with an arc is not straight
            Ellipse arc = Ellipse.Construct();
            arc.SetArc3Points(b, new GeoPoint(15, 15, 0), c, Plane.XYPlane);
            GeoObject.Path withArc = GeoObject.Path.Construct();
            withArc.Set(new ICurve[] { Line.TwoPoints(a, b), arc });
            Assert.AreEqual(2, withArc.CurveCount);
            Assert.IsFalse(RuledFaceStrips.StraightPieces(withArc, out corners));
            Assert.IsNull(corners);
            Assert.IsFalse(RuledFaceStrips.StraightPieces(arc, out corners));

            // in 2d a polyline counts by the length: 10 of 50, 40 of 50
            Polyline2D polyline2D = new Polyline2D(new[] { new GeoPoint2D(0, 0), new GeoPoint2D(10, 0), new GeoPoint2D(10, 30), new GeoPoint2D(0, 30) });
            Assert.IsTrue(RuledFaceStrips.StraightPieces(polyline2D, out corners));
            Assert.AreEqual(2, corners.Length);
            Assert.AreEqual(0.2, corners[0], 1e-12);
            Assert.AreEqual(0.8, corners[1], 1e-12);
            Assert.IsTrue((polyline2D.PointAt(corners[0]) | new GeoPoint2D(10, 0)) < 1e-9 && (polyline2D.PointAt(corners[1]) | new GeoPoint2D(10, 30)) < 1e-9);
            Path2D path2D = new Path2D(new ICurve2D[] { new Line2D(new GeoPoint2D(-5, 0), new GeoPoint2D(0, 0)), polyline2D });
            Assert.IsTrue(RuledFaceStrips.StraightPieces(path2D, out corners));
            CollectionAssert.AreEqual(new[] { 0.5, 0.6, 0.9 }, corners, Comparer<double>.Create((x, y) => Math.Abs(x - y) < 1e-12 ? 0 : x.CompareTo(y)));
            Assert.IsTrue(RuledFaceStrips.StraightPieces(new Line2D(new GeoPoint2D(0, 0), new GeoPoint2D(1, 1)), out corners));
            Assert.IsNull(corners);
            Assert.IsFalse(RuledFaceStrips.StraightPieces(new Circle2D(new GeoPoint2D(0, 0), 1), out corners));
        }

        /// <summary>
        /// <see cref="Polyline.TryPointDeriv2At"/> gives the point of <see cref="Polyline.PointAt"/> and the derivative by the
        /// position, of the segment the position is in. It returned false, and a surface made of a polyline took the
        /// difference of two points instead, which mixes the two segments close to a corner.
        /// </summary>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void DerivativeOfAPolyline(bool closed)
        {
            GeoPoint[] vertex = { new GeoPoint(0, 0, 0), new GeoPoint(10, 0, 0), new GeoPoint(10, 30, 0), new GeoPoint(0, 30, 5) };
            Polyline polyline = Polyline.Construct();
            polyline.SetPoints(vertex, closed);
            int segments = closed ? 4 : 3;
            for (int i = 0; i <= 60; i++)
            {
                double position = i / 60.0;
                Assert.IsTrue(polyline.TryPointDeriv2At(position, out GeoPoint point, out GeoVector deriv, out GeoVector deriv2), $"at {position}");
                Assert.IsTrue((point | polyline.PointAt(position)) < 1e-12, $"the point at {position}");
                Assert.IsTrue(deriv2.IsNullVector(), $"the second derivative at {position}");
                // at a vertex the following segment, at the end the last one
                int segment = Math.Min((int)Math.Floor(position * segments + 1e-9), segments - 1);
                GeoVector expected = segments * (vertex[(segment + 1) % vertex.Length] - vertex[segment]);
                Assert.IsTrue((deriv - expected).Length < 1e-9, $"the derivative at {position}: {deriv} instead of {expected}");
            }
            // within a segment it is the difference quotient
            const double h = 1e-6;
            foreach (double position in new[] { 0.1, 0.4, 0.9 })
            {
                polyline.TryPointDeriv2At(position, out _, out GeoVector deriv, out _);
                GeoVector quotient = (1.0 / (2 * h)) * (polyline.PointAt(position + h) - polyline.PointAt(position - h));
                Assert.IsTrue((deriv - quotient).Length < 1e-6, $"the difference quotient at {position}");
            }
        }

        /// <summary>
        /// The normal of a revolved polyline close to a corner is that of the cone the point is on, on both sides of the
        /// corner. The difference of two points across the corner gave a direction between the two segments there.
        /// </summary>
        [TestMethod]
        public void NormalOfARevolvedPolylineBesideACorner()
        {
            Face face = MakeFace("revolvedConesPolyline");
            ISurface surface = face.Surface;
            BoundingRect ext = face.Area.GetExtent();
            double corner = (ext.Bottom + ext.Top) / 2.0; // two segments of the same length
            double beside = ext.Height * 1e-7;
            foreach (double u in new[] { 0.0, 1.0, 2.5 })
            {
                GeoVector lower = surface.GetNormal(new GeoPoint2D(u, corner - beside)).Normalized;
                GeoVector upper = surface.GetNormal(new GeoPoint2D(u, corner + beside)).Normalized;
                GeoVector inLower = surface.GetNormal(new GeoPoint2D(u, (ext.Bottom + corner) / 2.0)).Normalized;
                GeoVector inUpper = surface.GetNormal(new GeoPoint2D(u, (corner + ext.Top) / 2.0)).Normalized;
                Assert.IsTrue((lower - inLower).Length < 1e-9, $"below the corner at u = {u}");
                Assert.IsTrue((upper - inUpper).Length < 1e-9, $"above the corner at u = {u}");
                Assert.IsTrue((upper - lower).Length > 0.5, "the two cones have different normals");
            }
        }
    }
}
