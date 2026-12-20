using CADability.Attribute;
using CADability.Curve2D;
using CADability.GeoObject;
using CADability.Shapes;
using System.Globalization;
using System.Reflection;
using System.Threading;

namespace CADability.Tests
{
    /// <summary>
    /// <see cref="HatchStyleContour"/> collected the contours of the spiral modes with a method that called itself once
    /// for each contour. A hatch with some thousand contours overflowed the stack, which ends the process and cannot
    /// be caught. The contours are collected in a loop now; the tests here show that a hatch with many contours is
    /// generated on a thread with a small stack and that ordinary hatches come out as they did with the recursion.
    /// </summary>
    [TestClass]
    public class HatchStyleContourTests
    {
        private const int Timeout = 120000;
        /// <summary>
        /// A quarter of the stack of a main thread on Windows. With the recursion this stack was enough for the 500
        /// contours of a square of 100 with a distance of 0.1 and overflowed with the 1000 contours of a distance of 0.05
        /// (Linux x64, Release, .NET 10).
        /// </summary>
        private const int SmallStack = 256 * 1024;

        private static CompoundShape Shape(string name)
        {
            switch (name)
            {
                case "square": return new CompoundShape(new SimpleShape(Border.MakeRectangle(0, 100, 0, 100)));
                case "rectangle with a hole":
                    return new CompoundShape(new SimpleShape(Border.MakeRectangle(0, 100, 0, 60), Border.MakeRectangle(30, 50, 20, 40)));
                case "circle": return new CompoundShape(new SimpleShape(Border.MakeCircle(new GeoPoint2D(50, 50), 40)));
                case "L":
                    return new CompoundShape(new SimpleShape(new Border(new GeoPoint2D[] {
                        new GeoPoint2D(0, 0), new GeoPoint2D(100, 0), new GeoPoint2D(100, 30), new GeoPoint2D(40, 30), new GeoPoint2D(40, 80), new GeoPoint2D(0, 80), new GeoPoint2D(0, 0) })));
                case "dumbbell":
                    // two squares joined by a narrow bridge: the contours split into two families after a few steps
                    return new CompoundShape(new SimpleShape(new Border(new GeoPoint2D[] {
                        new GeoPoint2D(0, 0), new GeoPoint2D(40, 0), new GeoPoint2D(40, 15), new GeoPoint2D(60, 15), new GeoPoint2D(60, 0), new GeoPoint2D(100, 0),
                        new GeoPoint2D(100, 40), new GeoPoint2D(60, 40), new GeoPoint2D(60, 25), new GeoPoint2D(40, 25), new GeoPoint2D(40, 40), new GeoPoint2D(0, 40), new GeoPoint2D(0, 0) })));
                case "two holes":
                    // the contours around the two holes meet each other and the outline: the number of holes changes on the way
                    return new CompoundShape(new SimpleShape(Border.MakeRectangle(0, 120, 0, 60), Border.MakeRectangle(20, 40, 20, 40), Border.MakeCircle(new GeoPoint2D(80, 30), 8)));
                case "circle with a slot":
                case "circle with a slot from a line":
                case "circle with a slot from a line back":
                    {
                        // A slot and a square hole in a circle. The same slot three times: its border starts at another point
                        // or runs the other way round, which decides where its contours start.
                        GeoPoint2D a = new GeoPoint2D(35, 45), b = new GeoPoint2D(60, 55);
                        Border slot = name == "circle with a slot" ? Border.MakeLongHole(a, b, 6, 6)
                            : name == "circle with a slot from a line" ? Border.MakeLongHole(new Line2D(a, b), 6) : Border.MakeLongHole(new Line2D(b, a), 6);
                        return new CompoundShape(new SimpleShape(Border.MakeCircle(new GeoPoint2D(50, 50), 45), slot, Border.MakeRectangle(60, 70, 25, 35)));
                    }
                case "two shapes":
                    return new CompoundShape(new SimpleShape(Border.MakeRectangle(0, 30, 0, 50)), new SimpleShape(Border.MakeCircle(new GeoPoint2D(70, 20), 20)));
                default: throw new ArgumentException(name);
            }
        }

        private static HatchStyleContour Style(HatchStyleContour.ESpiralMode mode, HatchStyleContour.EHoleMode holes, bool inbound, double distance)
        {
            HatchStyleContour style = new HatchStyleContour();
            style.SpiralMode = mode;
            style.HoleMode = holes;
            style.Inbound = inbound;
            style.LineDistance = distance;
            return style;
        }

        private static double TotalLength(GeoObjectList content)
        {
            double length = 0.0;
            foreach (IGeoObject go in content) length += ((ICurve)go).Length;
            return length;
        }

        /// <summary>
        /// Number of curves, their total length and a sum that depends on the order of the curves and on where each one
        /// starts, passes and ends.
        /// </summary>
        private static string Fingerprint(GeoObjectList content)
        {
            double sum = 0.0;
            for (int i = 0; i < content.Count; i++)
            {
                ICurve curve = (ICurve)content[i];
                GeoPoint s = curve.StartPoint, m = curve.PointAt(0.3), e = curve.EndPoint;
                sum += (i + 1) * (s.x + 2 * s.y + 3 * m.x + 5 * m.y + 7 * e.x + 11 * e.y);
            }
            return string.Format(CultureInfo.InvariantCulture, "{0}|{1:F4}|{2:F3}", content.Count, TotalLength(content), sum);
        }

        /// <summary>
        /// The content of ordinary hatches, recorded on 2026-12-20 with the recursive <c>GenerateBorderLists</c> of
        /// CADability 2.0.1 (commit c0e57665): the loop that replaced it has to return the same curves in the same order.
        /// The dumbbell and the shape with two holes change the number of outlines or holes on the way inwards, which is
        /// where the order of the lists is decided.
        /// <para>Ten lines were recorded anew with the change that joins the segments of a contour before the next one is made
        /// from it (see <see cref="ContoursAroundAHoleDoNotGainSegments"/>). The eight of the parallel contours of
        /// the rectangle with a hole, the L, the dumbbell and the two holes are the same contours in the same order with
        /// the same lengths, but each side is a single line instead of the pieces it was made of, and a closed contour
        /// may start at another of its corners; the sum depends on both. The spiral of the L with the holes skipped
        /// and <c>inbound</c> starts at another corner, the one where it starts when the holes are not skipped.</para>
        /// <para>Six lines were recorded anew when <see cref="Border.GetParallel"/> stopped adding a line of its own where it
        /// extends a line at a corner (see <c>BorderParallelCornersTests</c>); number and length of the curves are the
        /// same in all of them. In the four with the hole mode <c>both</c> and <c>inbound</c> (rectangle with a hole, two
        /// holes) the first contour around the square hole, which is added as it comes from <see cref="SimpleShape.Shrink"/>,
        /// is a path of 5 lines instead of 12, with the same start; the sum takes a point at 0.3 of the parameter of the
        /// path, which is another point then. In the two parallel hatches of the rectangle with a hole the four
        /// innermost contours, rectangles right of the hole, start at their lower left corner like the rectangle they
        /// are made of instead of the upper left: their four sides are equally long, and which one came first was
        /// decided by the last bits of their lengths.</para>
        /// </summary>
        [TestMethod]
        [Timeout(Timeout)]
        [DynamicData(nameof(OrdinaryHatches))]
        public void OrdinaryHatchIsGeneratedAsBefore(string shape, HatchStyleContour.ESpiralMode mode, HatchStyleContour.EHoleMode holes, bool inbound, string expected)
        {
            GeoObjectList content = Style(mode, holes, inbound, 3.0).GenerateContent(Shape(shape), Plane.XYPlane);
            string what = $"{shape}, {mode}, {holes}, inbound {inbound}: {Fingerprint(content)} instead of {expected}";
            string[] now = Fingerprint(content).Split('|'), before = expected.Split('|');
            Assert.AreEqual(before[0], now[0], what);
            // the numbers are compared with a tolerance, so that a last digit that differs between platforms does not matter
            for (int i = 1; i < 3; i++)
            {
                double b = double.Parse(before[i], CultureInfo.InvariantCulture), n = double.Parse(now[i], CultureInfo.InvariantCulture);
                Assert.AreEqual(b, n, 0.002 + 1e-9 * Math.Abs(b), what);
            }
        }

        public static IEnumerable<object[]> OrdinaryHatches
        {
            get
            {
                // '\r' too: a checkout on Windows may give the verbatim string below CRLF line ends
                string[] recorded = Recorded.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (string line in recorded)
                {
                    if (line.Trim().Length == 0) continue;
                    string[] parts = line.Trim().Split(';');
                    yield return new object[] { parts[0], Enum.Parse(typeof(HatchStyleContour.ESpiralMode), parts[1]), Enum.Parse(typeof(HatchStyleContour.EHoleMode), parts[2]), bool.Parse(parts[3]), parts[4] };
                }
            }
        }

        private const string Recorded = @"
square;Parallel;circumscribe;False;16|3136.0000|119734.400
square;Parallel;circumscribe;True;16|3136.0000|156046.400
square;ContourSpiral;circumscribe;False;1|3136.0000|511.200
square;ContourSpiral;circumscribe;True;1|3136.0000|1440.500
square;ContourSpiral;skip;False;1|3136.0000|511.200
square;ContourSpiral;skip;True;1|3136.0000|1440.500
square;ContourSpiral;both;False;1|3136.0000|511.200
square;ContourSpiral;both;True;1|3136.0000|1440.500
square;RoundSpiral;circumscribe;False;27|2946.9090|533858.574
square;RoundSpiral;circumscribe;True;27|2946.9090|555183.214
square;ContourSpiralClosed;circumscribe;False;1|3139.0000|519.000
square;ContourSpiralClosed;circumscribe;True;1|3139.0000|1681.000
square;ContourSpiralClosed;skip;False;1|3136.0000|511.200
square;ContourSpiralClosed;skip;True;1|3136.0000|1440.500
square;ContourSpiralClosed;both;False;1|3139.0000|519.000
square;ContourSpiralClosed;both;True;1|3139.0000|1681.000
rectangle with a hole;Parallel;circumscribe;False;12|1664.0000|56848.000
rectangle with a hole;Parallel;circumscribe;True;12|1664.0000|79662.400
rectangle with a hole;ContourSpiral;circumscribe;False;4|1664.0000|8694.800
rectangle with a hole;ContourSpiral;circumscribe;True;4|1664.0000|12032.200
rectangle with a hole;ContourSpiral;skip;False;8|1592.0000|37474.600
rectangle with a hole;ContourSpiral;skip;True;9|1592.0000|48040.500
rectangle with a hole;ContourSpiral;both;False;4|1664.0000|8694.800
rectangle with a hole;ContourSpiral;both;True;5|1768.0000|15492.200
rectangle with a hole;RoundSpiral;circumscribe;False;32|1468.4756|551787.103
rectangle with a hole;RoundSpiral;circumscribe;True;33|1461.6444|597419.109
rectangle with a hole;ContourSpiralClosed;circumscribe;False;4|1673.0000|8692.100
rectangle with a hole;ContourSpiralClosed;circumscribe;True;4|1673.0000|11819.500
rectangle with a hole;ContourSpiralClosed;skip;False;8|1592.0000|37474.600
rectangle with a hole;ContourSpiralClosed;skip;True;9|1592.0000|48040.500
rectangle with a hole;ContourSpiralClosed;both;False;4|1673.0000|8692.100
rectangle with a hole;ContourSpiralClosed;both;True;5|1777.0000|15279.500
circle;Parallel;circumscribe;False;13|1551.9468|137222.691
circle;Parallel;circumscribe;True;13|1551.9468|134691.799
circle;ContourSpiral;circumscribe;False;1|1559.0499|1529.387
circle;ContourSpiral;circumscribe;True;1|1559.0499|1221.189
circle;ContourSpiral;skip;False;1|1544.0599|1710.793
circle;ContourSpiral;skip;True;1|1544.0599|1247.354
circle;ContourSpiral;both;False;1|1559.0499|1529.387
circle;ContourSpiral;both;True;1|1559.0499|1221.189
circle;RoundSpiral;circumscribe;False;1|1436.0969|1829.395
circle;RoundSpiral;circumscribe;True;1|1436.0969|1587.914
circle;ContourSpiralClosed;circumscribe;False;1|1559.0499|1529.387
circle;ContourSpiralClosed;circumscribe;True;1|1559.0499|1221.189
circle;ContourSpiralClosed;skip;False;1|1544.0599|1710.793
circle;ContourSpiralClosed;skip;True;1|1544.0599|1247.354
circle;ContourSpiralClosed;both;False;1|1559.0499|1529.387
circle;ContourSpiralClosed;both;True;1|1559.0499|1221.189
L;Parallel;circumscribe;False;6|1416.0000|12758.400
L;Parallel;circumscribe;True;6|1416.0000|14159.400
L;ContourSpiral;circumscribe;False;1|1416.0000|1444.000
L;ContourSpiral;circumscribe;True;1|1416.0000|1109.000
L;ContourSpiral;skip;False;1|1416.0000|1444.000
L;ContourSpiral;skip;True;1|1416.0000|1109.000
L;ContourSpiral;both;False;1|1416.0000|1444.000
L;ContourSpiral;both;True;1|1416.0000|1109.000
L;RoundSpiral;circumscribe;False;30|1315.2919|451806.481
L;RoundSpiral;circumscribe;True;30|1322.4813|528750.731
L;ContourSpiralClosed;circumscribe;False;1|1419.0000|1465.000
L;ContourSpiralClosed;circumscribe;True;1|1419.0000|1230.400
L;ContourSpiralClosed;skip;False;1|1416.0000|1444.000
L;ContourSpiralClosed;skip;True;1|1416.0000|1109.000
L;ContourSpiralClosed;both;False;1|1419.0000|1465.000
L;ContourSpiralClosed;both;True;1|1419.0000|1230.400
dumbbell;Parallel;circumscribe;False;11|956.0000|52530.600
dumbbell;Parallel;circumscribe;True;11|956.0000|60639.000
dumbbell;ContourSpiral;circumscribe;False;3|956.0000|5168.800
dumbbell;ContourSpiral;circumscribe;True;3|956.0000|5237.000
dumbbell;ContourSpiral;skip;False;3|956.0000|5111.000
dumbbell;ContourSpiral;skip;True;3|956.0000|5492.200
dumbbell;ContourSpiral;both;False;3|956.0000|5168.800
dumbbell;ContourSpiral;both;True;3|956.0000|5237.000
dumbbell;RoundSpiral;circumscribe;False;35|807.1340|583163.751
dumbbell;RoundSpiral;circumscribe;True;35|807.1340|573670.793
dumbbell;ContourSpiralClosed;circumscribe;False;3|962.0000|5156.800
dumbbell;ContourSpiralClosed;circumscribe;True;3|962.0000|5277.000
dumbbell;ContourSpiralClosed;skip;False;3|962.0000|5123.000
dumbbell;ContourSpiralClosed;skip;True;3|962.0000|5532.200
dumbbell;ContourSpiralClosed;both;False;3|962.0000|5156.800
dumbbell;ContourSpiralClosed;both;True;3|962.0000|5277.000
two holes;Parallel;circumscribe;False;13|1978.2230|82824.509
two holes;Parallel;circumscribe;True;13|1978.2230|103781.164
two holes;ContourSpiral;circumscribe;False;5|1985.9228|17803.920
two holes;ContourSpiral;circumscribe;True;5|1985.9228|22525.148
two holes;ContourSpiral;skip;False;11|1831.4916|82782.204
two holes;ContourSpiral;skip;True;11|1830.4916|82912.514
two holes;ContourSpiral;both;False;5|1985.9228|17803.920
two holes;ContourSpiral;both;True;7|2159.0378|36135.609
two holes;RoundSpiral;circumscribe;False;46|1705.7371|1205657.704
two holes;RoundSpiral;circumscribe;True;47|1708.9248|1318084.699
two holes;ContourSpiralClosed;circumscribe;False;5|2000.5228|17564.491
two holes;ContourSpiralClosed;circumscribe;True;5|2000.5228|21240.504
two holes;ContourSpiralClosed;skip;False;11|1831.4916|82782.204
two holes;ContourSpiralClosed;skip;True;11|1830.4916|82912.514
two holes;ContourSpiralClosed;both;False;5|2000.5228|17564.491
two holes;ContourSpiralClosed;both;True;7|2173.6379|34850.965
two shapes;Parallel;circumscribe;False;10|758.1416|42010.642
two shapes;Parallel;circumscribe;True;10|758.1416|51688.535
two shapes;ContourSpiral;circumscribe;False;2|764.2029|2545.640
two shapes;ContourSpiral;circumscribe;True;2|764.2029|2780.707
two shapes;ContourSpiral;skip;False;2|753.9569|2291.661
two shapes;ContourSpiral;skip;True;2|753.9569|2748.166
two shapes;ContourSpiral;both;False;2|764.2029|2545.640
two shapes;ContourSpiral;both;True;2|764.2029|2780.707
two shapes;RoundSpiral;circumscribe;False;23|656.7484|225059.764
two shapes;RoundSpiral;circumscribe;True;24|657.9317|274954.980
two shapes;ContourSpiralClosed;circumscribe;False;2|767.2029|2622.140
two shapes;ContourSpiralClosed;circumscribe;True;2|767.2029|2824.507
two shapes;ContourSpiralClosed;skip;False;2|753.9569|2291.661
two shapes;ContourSpiralClosed;skip;True;2|753.9569|2748.166
two shapes;ContourSpiralClosed;both;False;2|767.2029|2622.140
two shapes;ContourSpiralClosed;both;True;2|767.2029|2824.507
";

        /// <summary>Prints the lines of <see cref="Recorded"/>; run by hand to record them anew after an intended change.</summary>
        [TestMethod]
        [Ignore("Tool to record the expected values of OrdinaryHatchIsGeneratedAsBefore")]
        public void RecordOrdinaryHatches()
        {
            foreach (string shape in new[] { "square", "rectangle with a hole", "circle", "L", "dumbbell", "two holes", "two shapes" })
                foreach (HatchStyleContour.ESpiralMode mode in Enum.GetValues(typeof(HatchStyleContour.ESpiralMode)))
                    foreach (HatchStyleContour.EHoleMode holes in Enum.GetValues(typeof(HatchStyleContour.EHoleMode)))
                        foreach (bool inbound in new[] { false, true })
                        {
                            // the hole mode makes no difference to the parallel contours and to the round spiral
                            if (holes != HatchStyleContour.EHoleMode.circumscribe && (mode == HatchStyleContour.ESpiralMode.Parallel || mode == HatchStyleContour.ESpiralMode.RoundSpiral)) continue;
                            GeoObjectList content = Style(mode, holes, inbound, 3.0).GenerateContent(Shape(shape), Plane.XYPlane);
                            Console.WriteLine($"{shape};{mode};{holes};{inbound};{Fingerprint(content)}");
                        }
        }

        /// <summary>
        /// The contours around a hole were slow, and slower with each contour: the rectangle with a hole took 6 s with a
        /// distance of 0.05 and 60 s with 0.02. The parallel of a hole extends its sides at each corner by a line up to
        /// the point where they meet, and these lines stayed segments of their own, so the hole gained eight segments
        /// with every contour and the 200th contour was the parallel of a border with 1600 segments. The time is not
        /// measured here, but what it came from: no contour has more segments than the parallel of a rectangle (twelve,
        /// and one more where the border starts in the middle of a side). Before, the widest contour around the hole
        /// at this distance had 316 segments. <c>GenerateBorderLists</c> returns the contours as they are made, before
        /// the spiral joins their segments.
        /// </summary>
        [TestMethod]
        [Timeout(Timeout)]
        public void ContoursAroundAHoleDoNotGainSegments()
        {
            const double distance = 0.25;
            HatchStyleContour style = Style(HatchStyleContour.ESpiralMode.ContourSpiral, HatchStyleContour.EHoleMode.circumscribe, true, distance);
            SimpleShape shape = Shape("rectangle with a hole").SimpleShapes[0].Shrink(distance).SimpleShapes[0];
            MethodInfo? generateBorderLists = typeof(HatchStyleContour).GetMethod("GenerateBorderLists", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(generateBorderLists, "HatchStyleContour.GenerateBorderLists");
            List<List<Border>> lists = (List<List<Border>>)generateBorderLists.Invoke(style, new object[] { shape })!;
            int contours = 0, most = 0;
            foreach (List<Border> list in lists)
            {
                contours += list.Count;
                foreach (Border border in list) most = Math.Max(most, border.Count);
            }
            Console.WriteLine($"{lists.Count} lists, {contours} contours, at most {most} segments");
            Assert.IsTrue(contours > 150, $"{contours} contours");
            Assert.IsTrue(most <= 16, $"a contour with {most} segments");
        }

        /// <summary>
        /// The same for the parallel contours, which are drawn as they are made: around the hole of the rectangle the
        /// contour number n was a path of 4 + 8 n lines, 58842 lines for the 398 contours of a distance of 0.1 (1.3 s,
        /// and 5.4 s for a distance of 0.05). Each side of a contour is one line now, two where the contour starts.
        /// </summary>
        [TestMethod]
        [Timeout(Timeout)]
        public void ParallelContoursAroundAHoleDoNotGainSegments()
        {
            GeoObjectList content = Style(HatchStyleContour.ESpiralMode.Parallel, HatchStyleContour.EHoleMode.circumscribe, true, 0.25).GenerateContent(Shape("rectangle with a hole"), Plane.XYPlane);
            int most = 0;
            foreach (IGeoObject go in content) most = Math.Max(most, go is CADability.GeoObject.Path path ? path.CurveCount : go is Polyline polyline ? polyline.Vertices.Length : 1);
            Console.WriteLine($"{content.Count} contours, at most {most} segments, length {TotalLength(content)}");
            Assert.AreEqual(158, content.Count, "number of contours");
            Assert.AreEqual(22080.0, TotalLength(content), 0.01, "total length");
            Assert.IsTrue(most <= 8, $"a contour with {most} segments");
        }

        /// <summary>
        /// With the segments of each contour joined the shape with two holes also keeps its innermost contours, which were
        /// lost before: from 16 inwards (the contours left and right of the round hole, where the contours of the outline
        /// and of the square hole have met) contours were missing or too short. The expected lengths were checked
        /// against the length of the lines of equal distance to the border, counted on a grid of 0.01 with the corners
        /// of the square hole extended to a point as the hatch does: 133.8 at a distance of 16 from the border, where
        /// it was 100.4 before, 33.8 instead of 25.4 at 17. The totals before were 2918.16, 6224.84 and 12794.37.
        /// </summary>
        [TestMethod]
        [Timeout(Timeout)]
        [DataRow(2.0, 20, 2951.61)]
        [DataRow(1.0, 45, 6266.75)]
        [DataRow(0.5, 95, 12854.52)]
        public void InnermostContoursAreNotLost(double distance, int contours, double length)
        {
            GeoObjectList content = Style(HatchStyleContour.ESpiralMode.Parallel, HatchStyleContour.EHoleMode.circumscribe, true, distance).GenerateContent(Shape("two holes"), Plane.XYPlane);
            Console.WriteLine($"{content.Count} contours, length {TotalLength(content)}");
            Assert.AreEqual(contours, content.Count, "number of contours");
            Assert.AreEqual(length, TotalLength(content), 0.05, "total length");
        }

        /// <summary>
        /// Some thousand contours on a thread with a small stack. With the recursion the three hatches of the square in
        /// the modes <c>ContourSpiral</c> and <c>ContourSpiralClosed</c> overflowed this stack, which ended the process with
        /// "Stack overflow". <c>Parallel</c> and <c>RoundSpiral</c> never recursed and are here to stay that way. The
        /// rectangle with a hole takes much longer for each contour, hence the larger distance: its 250 contours did not
        /// overflow the stack, they are here for the lists of the holes, 100 steps long before hole and outline meet.
        /// The square has 50 / distance contours; the spiral through them and the round spiral are about as long as the
        /// area divided by the distance, the parallel contours exactly so.
        /// </summary>
        [TestMethod]
        [Timeout(Timeout)]
        [DataRow(HatchStyleContour.ESpiralMode.ContourSpiral, HatchStyleContour.EHoleMode.circumscribe, "square", 0.01, 1, 1e6)]
        [DataRow(HatchStyleContour.ESpiralMode.ContourSpiralClosed, HatchStyleContour.EHoleMode.circumscribe, "square", 0.01, 1, 1e6)]
        [DataRow(HatchStyleContour.ESpiralMode.ContourSpiral, HatchStyleContour.EHoleMode.skip, "square", 0.01, 1, 1e6)]
        [DataRow(HatchStyleContour.ESpiralMode.Parallel, HatchStyleContour.EHoleMode.circumscribe, "square", 0.01, 5000, 1e6)]
        [DataRow(HatchStyleContour.ESpiralMode.ContourSpiral, HatchStyleContour.EHoleMode.circumscribe, "rectangle with a hole", 0.1, 4, 5.6e4)]
        [DataRow(HatchStyleContour.ESpiralMode.ContourSpiral, HatchStyleContour.EHoleMode.both, "rectangle with a hole", 0.1, 5, 5.6e4)]
        [DataRow(HatchStyleContour.ESpiralMode.RoundSpiral, HatchStyleContour.EHoleMode.circumscribe, "square", 0.05, 0, 2e5)]
        public void ManyContoursNeedNoDeepStack(HatchStyleContour.ESpiralMode mode, HatchStyleContour.EHoleMode holes, string shape, double distance, int curves, double length)
        {
            GeoObjectList? content = null;
            Exception? failed = null;
            Thread thread = new Thread(() =>
            {
                try { content = Style(mode, holes, true, distance).GenerateContent(Shape(shape), Plane.XYPlane); }
                catch (Exception ex) { failed = ex; }
            }, SmallStack);
            thread.Start();
            thread.Join();
            Assert.IsNull(failed, failed?.ToString());
            Assert.IsNotNull(content);
            Console.WriteLine($"{content.Count} curves, length {TotalLength(content)}");
            if (curves > 0) Assert.AreEqual(curves, content.Count, curves < 10 ? 0 : 1, "number of curves");
            else Assert.IsTrue(content.Count > 0, "number of curves");
            Assert.AreEqual(length, TotalLength(content), length * 0.01, "total length");
        }

        /// <summary>
        /// The distance of a point in the shape "circle with a slot" to its border: to the circle, to the slot and to the
        /// square hole, negative for a point outside the circle or in a hole.
        /// </summary>
        private static double DistanceToBorderOfCircleWithASlot(GeoPoint2D p)
        {
            double circle = 45 - (p | new GeoPoint2D(50, 50));
            GeoPoint2D a = new GeoPoint2D(35, 45), b = new GeoPoint2D(60, 55);
            double par = Math.Max(0.0, Math.Min(1.0, ((p - a) * (b - a)) / ((b - a) * (b - a))));
            double slot = (p | (a + par * (b - a))) - 6;
            double dx = Math.Max(60 - p.x, p.x - 70), dy = Math.Max(25 - p.y, p.y - 35); // both negative in the square
            double square = dx > 0 && dy > 0 ? Math.Sqrt(dx * dx + dy * dy) : Math.Max(dx, dy);
            return Math.Min(circle, Math.Min(slot, square));
        }

        /// <summary>
        /// The spiral modes threw an <see cref="IndexOutOfRangeException"/> for a circle with a slot and a square hole
        /// (<c>Path2D.StartPoint</c> of a path without segments, from <c>MakeSpiral</c>), in 40 of the 504 cases here: with the slot
        /// made from a line in either direction, when the contours run against the direction of the spiral
        /// (<c>CounterClock</c> differs from <c>Inbound</c>), with the holes circumscribed. The connection from an inner
        /// contour met the next contour within 1e-6 of a segment of the point where that contour starts, and
        /// <c>Path2D.Split</c> returns a path without segments as one of the two parts then.
        /// <para>The hatch has to be complete as well: no curve leaves the shape or comes closer to its border than the
        /// first distance, every point of the shape that is at least the first distance away from the border has a curve
        /// nearby, and the curves are as long as the parallel contours of the same shape together, which the spiral
        /// connects (longer with <c>both</c>, which adds a contour around each hole).</para>
        /// </summary>
        [TestMethod]
        [Timeout(Timeout)]
        [DynamicData(nameof(SpiralsAroundASlot))]
        public void SpiralAroundASlotIsComplete(string shapeName, HatchStyleContour.ESpiralMode mode, HatchStyleContour.EHoleMode holes, bool inbound, bool counterClock, double first, double distance)
        {
            CompoundShape shape = Shape(shapeName);
            HatchStyleContour style = Style(mode, holes, inbound, distance);
            style.CounterClock = counterClock;
            style.FirstDistance = first;
            GeoObjectList content = style.GenerateContent(shape, Plane.XYPlane);
            HatchStyleContour parallelStyle = Style(HatchStyleContour.ESpiralMode.Parallel, holes, inbound, distance);
            parallelStyle.CounterClock = counterClock;
            parallelStyle.FirstDistance = first;
            double parallel = TotalLength(parallelStyle.GenerateContent(shape, Plane.XYPlane));
            if (first == 0.0) first = distance; // as the hatch style does

            // points on the curves, closer to each other than a quarter of the distance, in a grid of cells of the distance
            Dictionary<(int, int), List<GeoPoint2D>> cells = new Dictionary<(int, int), List<GeoPoint2D>>();
            double closest = double.MaxValue;
            foreach (IGeoObject go in content)
            {
                ICurve curve = (ICurve)go;
                ICurve[] parts = go is CADability.GeoObject.Path path ? path.Curves : new ICurve[] { curve };
                foreach (ICurve part in parts)
                {
                    int n = Math.Max(4, (int)Math.Ceiling(part.Length / distance * 4));
                    for (int i = 0; i <= n; i++)
                    {
                        GeoPoint2D p = part.PointAt((double)i / n).To2D();
                        closest = Math.Min(closest, DistanceToBorderOfCircleWithASlot(p));
                        (int, int) cell = ((int)Math.Floor(p.x / distance), (int)Math.Floor(p.y / distance));
                        if (!cells.TryGetValue(cell, out List<GeoPoint2D>? list)) cells[cell] = list = new List<GeoPoint2D>();
                        list.Add(p);
                    }
                }
            }
            // the points of a grid in the shape that are far enough from the border: how far is the next curve?
            double step = Math.Max(distance, 0.5), widest = 0.0;
            const int reach = 4; // cells
            for (double x = 5 + step / 3; x < 95; x += step)
                for (double y = 5 + step / 3; y < 95; y += step)
                {
                    GeoPoint2D p = new GeoPoint2D(x, y);
                    if (DistanceToBorderOfCircleWithASlot(p) < first) continue;
                    int cx = (int)Math.Floor(x / distance), cy = (int)Math.Floor(y / distance);
                    double next = reach * distance;
                    for (int i = cx - reach; i <= cx + reach; i++)
                        for (int j = cy - reach; j <= cy + reach; j++)
                            if (cells.TryGetValue((i, j), out List<GeoPoint2D>? list))
                                foreach (GeoPoint2D q in list) next = Math.Min(next, p | q);
                    widest = Math.Max(widest, next);
                }
            double length = TotalLength(content);
            string what = $"{content.Count} curves, length {length:F2}, {length / parallel:F3} of the parallel contours, closest to the border {closest:F4}, widest gap {widest / distance:F2} distances";
            Console.WriteLine(what);
            Assert.IsTrue(content.Count > 0, what);
            // the circle is hatched as it is, so only the rounding of the contours is to allow for
            Assert.IsTrue(closest > first - 1e-3, "a curve leaves the shape shrunk by the first distance: " + what);
            // measured: at most 0.94 distances, where the contours end in a corner or a connection replaces a piece
            Assert.IsTrue(widest < 1.2 * distance, "a part of the shape is left out: " + what);
            // measured: 1.005 to 1.055 with the holes circumscribed, up to 1.156 with both (a contour more around each hole),
            // 0.927 to 0.998 with the holes skipped (the contours are those of the outline alone, cut at the holes)
            Assert.IsTrue(length > 0.9 * parallel && length < 1.2 * parallel, "length: " + what);
        }

        public static IEnumerable<object[]> SpiralsAroundASlot
        {
            get
            {
                foreach (string shape in new[] { "circle with a slot", "circle with a slot from a line", "circle with a slot from a line back" })
                    foreach (HatchStyleContour.ESpiralMode mode in new[] { HatchStyleContour.ESpiralMode.ContourSpiral, HatchStyleContour.ESpiralMode.ContourSpiralClosed })
                        foreach (HatchStyleContour.EHoleMode holes in Enum.GetValues(typeof(HatchStyleContour.EHoleMode)))
                            foreach (bool inbound in new[] { false, true })
                                foreach (bool counterClock in new[] { false, true })
                                    foreach (double first in new[] { 0.0, 1.0 })
                                        foreach (double distance in new[] { 0.2, 0.5, 1.3, 3.0 })
                                        {
                                            if (distance < 0.5 && first != 0.0) continue; // the many contours once only
                                            yield return new object[] { shape, mode, holes, inbound, counterClock, first, distance };
                                        }
            }
        }
    }
}
