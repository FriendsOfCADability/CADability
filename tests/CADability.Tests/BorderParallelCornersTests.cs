using CADability.Curve2D;
using CADability.Shapes;
using System.Diagnostics;
using System.Globalization;

namespace CADability.Tests
{
    /// <summary>
    /// <see cref="Border.GetParallel"/> extends the two parallels at an outside corner up to the point where they meet.
    /// The extensions were lines of their own, also where they extend a line: the parallel of a square to the outside
    /// had twelve segments instead of four, the parallel of that one twenty, and so on, eight more with every step.
    /// Whoever makes parallels in a loop (the contours of a hatch around a hole, <see cref="SimpleShape.Shrink"/> of a
    /// shape with an inward corner) got borders that grew without limit, and slower with each step. A line is
    /// extended by moving its end now; only a curve that is not a line gets a line as extension.
    /// </summary>
    [TestClass]
    public class BorderParallelCornersTests
    {
        private const int Timeout = 120000;

        /// <summary>No two consecutive segments of the border are lines that continue each other, except where the border closes.</summary>
        private static void AssertNoLineInPieces(Border border, string what)
        {
            ICurve2D[] segments = border.Segments;
            for (int i = 1; i < segments.Length; ++i)
            {
                if (segments[i - 1] is Line2D && segments[i] is Line2D)
                {
                    SweepAngle turn = new SweepAngle(segments[i - 1].EndDirection, segments[i].StartDirection);
                    Assert.IsTrue(Math.Abs(turn.Radian) > 1e-6, $"{what}: the segments {i - 1} and {i} of {segments.Length} are two pieces of one line");
                }
            }
        }

        private static Border Single(Border[] parallel, string what)
        {
            Assert.AreEqual(1, parallel.Length, what + ": number of parallels");
            Assert.IsTrue(parallel[0].IsClosed, what + ": closed");
            return parallel[0];
        }

        /// <summary>
        /// The parallel of a square to the outside is a square: four lines, and a fifth one because the parallel starts
        /// where the parallel of the first side starts, which is not a corner. There were twelve.
        /// </summary>
        [TestMethod]
        [Timeout(Timeout)]
        [DataRow(1.0)]
        [DataRow(0.05)]
        [DataRow(7.5)]
        public void ParallelOfASquareHasOneLineForEachSide(double dist)
        {
            Border square = Border.MakeRectangle(30, 50, 20, 40);
            Border parallel = Single(square.GetParallel(dist, false, 0.0, 0.0), "square");
            Console.WriteLine($"{parallel.Count} segments, starts at {parallel.StartPoint}");
            Assert.AreEqual(5, parallel.Count, "number of segments");
            foreach (ICurve2D segment in parallel.Segments) Assert.IsInstanceOfType(segment, typeof(Line2D));
            AssertNoLineInPieces(parallel, "square");
            Assert.AreEqual((20 + 2 * dist) * (20 + 2 * dist), parallel.Area, 1e-9, "area");
            // the parallel starts where it did before: at the parallel of the point where the square starts
            Assert.IsTrue((parallel.StartPoint | new GeoPoint2D(30, 20 - dist)) < 1e-9, $"starts at {parallel.StartPoint}");
        }

        /// <summary>
        /// 200 parallels, each one made from the one before: the border had 4 + 8 n segments after n steps, 1604 in the
        /// end, and the last steps took a hundred times as long as the first. It keeps its five segments now.
        /// </summary>
        [TestMethod]
        [Timeout(Timeout)]
        [DataRow(0.05)]
        [DataRow(0.25)]
        public void RepeatedParallelsDoNotGainSegments(double dist)
        {
            Border border = Border.MakeRectangle(30, 50, 20, 40);
            Stopwatch sw = Stopwatch.StartNew();
            for (int i = 1; i <= 200; ++i)
            {
                border = Single(border.GetParallel(dist, false, 0.0, 0.0), "step " + i);
                Assert.IsTrue(border.Count <= 5, $"step {i}: {border.Count} segments");
                AssertNoLineInPieces(border, "step " + i);
            }
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "200 parallels of {0}: {1:F3} s, {2} segments", dist, sw.Elapsed.TotalSeconds, border.Count));
            double side = 20 + 400 * dist;
            Assert.AreEqual(side * side, border.Area, 1e-6, "area");
            Assert.IsTrue((border.StartPoint | new GeoPoint2D(30, 20 - 200 * dist)) < 1e-6, $"starts at {border.StartPoint}");
        }

        /// <summary>
        /// The rectangle 100 x 60 with a hole of 20 x 20, shrunk again and again until the hole meets the outline: the hole
        /// had 4 + 8 n segments after n steps (1444 after 180 steps of 0.05).
        /// </summary>
        [TestMethod]
        [Timeout(Timeout)]
        [DataRow(0.05, 199)]
        [DataRow(0.25, 39)]
        public void ShrinkingAShapeWithAHoleDoesNotGainSegments(double dist, int expectedSteps)
        {
            SimpleShape shape = new SimpleShape(Border.MakeRectangle(0, 100, 0, 60), Border.MakeRectangle(30, 50, 20, 40));
            Stopwatch sw = Stopwatch.StartNew();
            int steps = 0, most = 0;
            while (true)
            {
                CompoundShape shrunk = shape.Shrink(dist);
                if (shrunk.SimpleShapes.Length != 1 || shrunk.SimpleShapes[0].NumHoles != 1) break;
                shape = shrunk.SimpleShapes[0];
                ++steps;
                most = Math.Max(most, shape.Outline.Count + shape.Hole(0).Count);
                double t = steps * dist;
                Assert.AreEqual((100 - 2 * t) * (60 - 2 * t) - (20 + 2 * t) * (20 + 2 * t), shape.Area, 1e-6, $"area after {steps} steps");
                Assert.IsTrue(steps <= expectedSteps, "more steps than there is room for");
            }
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0} steps of {1}: {2:F3} s, at most {3} segments", steps, dist, sw.Elapsed.TotalSeconds, most));
            Assert.AreEqual(expectedSteps, steps, "number of steps");
            Assert.IsTrue(most <= 9, $"outline and hole with {most} segments");
        }

        /// <summary>
        /// The inward corner of an L is an outside corner for the parallel to the inside: the outline gained two segments
        /// with every step of <see cref="SimpleShape.Shrink"/>.
        /// </summary>
        [TestMethod]
        [Timeout(Timeout)]
        public void ShrinkingAnLDoesNotGainSegments()
        {
            SimpleShape shape = new SimpleShape(new Border(new GeoPoint2D[] {
                new GeoPoint2D(0, 0), new GeoPoint2D(100, 0), new GeoPoint2D(100, 30), new GeoPoint2D(40, 30), new GeoPoint2D(40, 80), new GeoPoint2D(0, 80), new GeoPoint2D(0, 0) }));
            const double dist = 0.1;
            for (int i = 1; i <= 100; ++i)
            {
                CompoundShape shrunk = shape.Shrink(dist);
                Assert.AreEqual(1, shrunk.SimpleShapes.Length, $"step {i}: number of shapes");
                shape = shrunk.SimpleShapes[0];
                double t = i * dist;
                Assert.AreEqual((100 - 2 * t) * (30 - 2 * t) + (40 - 2 * t) * 50, shape.Area, 1e-6, $"area after {i} steps");
                Assert.IsTrue(shape.Outline.Count <= 7, $"step {i}: {shape.Outline.Count} segments");
                AssertNoLineInPieces(shape.Outline, "step " + i);
            }
        }

        /// <summary>
        /// Half a disc: at both ends of the diameter a line and an arc meet in a corner. The arc is extended by a line
        /// as before, the diameter gets longer. With the corners extended to a tip the parallel at a distance of d is
        /// half a disc of radius r + d and a rectangle of 2 (r + d) by d below it.
        /// </summary>
        [TestMethod]
        [Timeout(Timeout)]
        public void AnArcIsExtendedByALineAndALineGetsLonger()
        {
            const double r = 10.0, dist = 0.5;
            Border border = new Border(new ICurve2D[] {
                new Line2D(new GeoPoint2D(-r, 0), new GeoPoint2D(r, 0)),
                new Arc2D(GeoPoint2D.Origin, r, new GeoPoint2D(r, 0), new GeoPoint2D(-r, 0), true) });
            for (int i = 1; i <= 20; ++i)
            {
                border = Single(border.GetParallel(dist, false, 0.0, 0.0), "step " + i);
                double d = i * dist;
                Assert.AreEqual(Math.PI * (r + d) * (r + d) / 2 + 2 * (r + d) * d, border.Area, 1e-6, $"area after {i} steps");
                // the diameter, the arc, a line at each end of the arc, and one more where the border starts
                Assert.IsTrue(border.Count <= 5, $"step {i}: {border.Count} segments");
                AssertNoLineInPieces(border, "step " + i);
            }
        }

        /// <summary>
        /// Two arcs meeting in two corners (a lens): there is no line to make longer, each arc is extended by a line at
        /// both ends, once. The next parallels move these lines and add nothing.
        /// </summary>
        [TestMethod]
        [Timeout(Timeout)]
        public void ALensGetsItsTipsOnce()
        {
            // two arcs of radius 10 through (0, 6) and (0, -6), around (-8, 0) and (8, 0)
            GeoPoint2D top = new GeoPoint2D(0, 6), bottom = new GeoPoint2D(0, -6);
            Border border = new Border(new ICurve2D[] {
                new Arc2D(new GeoPoint2D(-8, 0), 10, bottom, top, true),
                new Arc2D(new GeoPoint2D(8, 0), 10, top, bottom, true) });
            double area = border.Area;
            for (int i = 1; i <= 20; ++i)
            {
                border = Single(border.GetParallel(0.25, false, 0.0, 0.0), "step " + i);
                Assert.IsTrue(border.Count <= 6, $"step {i}: {border.Count} segments");
                Assert.IsTrue(border.Area > area, $"step {i}: the area grows");
                area = border.Area;
            }
        }

        /// <summary>
        /// An open border: the parallel on the outside of a corner is two lines that meet in a point, without lines of
        /// their own between them. The parallel of an open border is also cut where the circles around its ends cross
        /// it, at the distance from both ends, which has nothing to do with the corner: four segments, there were six.
        /// </summary>
        [TestMethod]
        [Timeout(Timeout)]
        public void ParallelOfAnOpenCornerMeetsInOnePoint()
        {
            Border corner = new Border(new ICurve2D[] { new Line2D(new GeoPoint2D(0, 0), new GeoPoint2D(10, 0)), new Line2D(new GeoPoint2D(10, 0), new GeoPoint2D(10, 10)) });
            Assert.IsFalse(corner.IsClosed);
            Border[] parallel = corner.GetParallel(1.0, false, 0.0, 0.0); // to the right, which is the outside of this corner
            Assert.AreEqual(1, parallel.Length, "number of parallels");
            ICurve2D[] segments = parallel[0].Segments;
            Console.WriteLine($"{segments.Length} segments from {parallel[0].StartPoint} to {parallel[0].EndPoint}");
            Assert.AreEqual(4, segments.Length, "number of segments");
            Assert.IsTrue((parallel[0].StartPoint | new GeoPoint2D(0, -1)) < 1e-9, $"starts at {parallel[0].StartPoint}");
            Assert.IsTrue((parallel[0].EndPoint | new GeoPoint2D(11, 10)) < 1e-9, $"ends at {parallel[0].EndPoint}");
            // the only corner is the point where the two parallels meet
            int corners = 0;
            for (int i = 1; i < segments.Length; ++i)
            {
                if (Math.Abs(new SweepAngle(segments[i - 1].EndDirection, segments[i].StartDirection).Radian) < 1e-6) continue;
                ++corners;
                Assert.IsTrue((segments[i].StartPoint | new GeoPoint2D(11, -1)) < 1e-9, $"corner at {segments[i].StartPoint}");
            }
            Assert.AreEqual(1, corners, "number of corners");
        }

        /// <summary>
        /// The parallel of a rectangle to the inside is made of four pieces, one for each side, which are connected
        /// starting with the longest. The opposite sides are equally long, a square has four of them, and which of the
        /// equally long ones came first depended on the last bits of their lengths: the parallel started at one corner
        /// or another, depending on where the rectangle was and how it was calculated. Of equally long pieces the first
        /// one along the border comes first now, so rectangles of one kind all start at the same corner.
        /// </summary>
        [TestMethod]
        [Timeout(Timeout)]
        [DataRow("wide")]
        [DataRow("tall")]
        [DataRow("square")]
        public void ParallelsOfRectanglesStartAtTheSameCorner(string kind)
        {
            Random random = new Random(20261220);
            int[] startsAt = new int[4]; // lower left, lower right, upper right, upper left
            for (int i = 0; i < 300; ++i)
            {
                double left = random.NextDouble() * 100, bottom = random.NextDouble() * 100;
                double shortSide = 10 + random.NextDouble() * 20, longSide = shortSide + 5 + random.NextDouble() * 30;
                double width = kind == "tall" ? shortSide : longSide, height = kind == "wide" ? shortSide : longSide;
                if (kind == "square") width = height;
                double dist = 0.5 + random.NextDouble();
                Border rectangle = Border.MakeRectangle(left, left + width, bottom, bottom + height);
                Border parallel = Single(rectangle.GetParallel(-dist, false, 0.0, 0.0), "rectangle " + i);
                Assert.AreEqual(4, parallel.Count, $"rectangle {i}: number of segments");
                GeoPoint2D[] corners = new GeoPoint2D[] {
                    new GeoPoint2D(left + dist, bottom + dist), new GeoPoint2D(left + width - dist, bottom + dist),
                    new GeoPoint2D(left + width - dist, bottom + height - dist), new GeoPoint2D(left + dist, bottom + height - dist) };
                int corner = Array.FindIndex(corners, c => (c | parallel.StartPoint) < 1e-9);
                Assert.IsTrue(corner >= 0, $"rectangle {i} starts at {parallel.StartPoint}, which is no corner");
                ++startsAt[corner];
            }
            Console.WriteLine($"{kind}: {startsAt[0]} start at the lower left corner, {startsAt[1]} lower right, {startsAt[2]} upper right, {startsAt[3]} upper left");
            Assert.AreEqual(1, startsAt.Count(n => n > 0), $"corners at which the parallels start: {startsAt[0]} lower left, {startsAt[1]} lower right, {startsAt[2]} upper right, {startsAt[3]} upper left");
        }
    }
}
