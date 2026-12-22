using CADability.Actions;
using CADability.GeoObject;

namespace CADability.Tests
{
    /// <summary>
    /// What the trim and extend tools before 1.10 (<c>ToolsTrim</c>, <c>ToolsTrimSplit</c>, <c>ToolsExpand</c>) could do
    /// and <see cref="TrimObjectsAction"/> and <see cref="ExpandObjectsAction"/> had lost (#684): trimming at self
    /// intersections, removing a curve without intersections, an intersection at the seam of a closed curve, the stop
    /// curve kept when the tool repeats, and the distance from the target when extending. Also an intersection with the
    /// stop curve beyond the end of the trimmed curve, which gave wrong geometry.
    /// </summary>
    [TestClass]
    public class TrimAndExpandTests
    {
        private static Line L(double x1, double y1, double x2, double y2)
        {
            Line line = Line.Construct();
            line.SetTwoPoints(new GeoPoint(x1, y1, 0), new GeoPoint(x2, y2, 0));
            return line;
        }

        private static Polyline Poly(bool closed, params double[] xy)
        {
            GeoPoint[] points = new GeoPoint[xy.Length / 2];
            for (int i = 0; i < points.Length; i++) points[i] = new GeoPoint(xy[2 * i], xy[2 * i + 1], 0);
            Polyline polyline = Polyline.Construct();
            polyline.SetPoints(points, closed);
            return polyline;
        }

        private static double Length(IEnumerable<ICurve> curves) => curves.Sum(c => c.Length);

        private static void AssertPoint(GeoPoint expected, GeoPoint actual, string message)
            => Assert.AreEqual(0.0, expected | actual, 1e-9, $"{message}: expected {expected}, got {actual}");

        [TestMethod]
        public void trimming_at_another_curve_removes_the_picked_part()
        {
            Line line = L(0, 0, 10, 0);
            var info = TrimObjectsAction.ComputeTrimInfo(line, 0.2, null, new ICurve[] { L(4, -5, 4, 5) }, true)!;
            List<ICurve> remaining = TrimObjectsAction.GetRemainingParts(info);
            Assert.AreEqual(1, remaining.Count);
            AssertPoint(new GeoPoint(4, 0, 0), remaining[0].StartPoint, "starts at the crossing");
            AssertPoint(new GeoPoint(10, 0, 0), remaining[0].EndPoint, "keeps the far end");
        }

        [TestMethod]
        public void trimming_at_a_self_intersection()
        {
            // an open polyline whose first and last segment cross at (5, 5)
            Polyline zigzag = Poly(false, 0, 0, 10, 10, 10, 0, 0, 10);
            double length = zigzag.Length;
            double pick = zigzag.PositionOf(new GeoPoint(1, 1, 0));
            var info = TrimObjectsAction.ComputeTrimInfo(zigzag, pick, null, new ICurve[0], true);
            Assert.IsNotNull(info, "the self intersection is a place to trim at");
            Assert.IsFalse(info.whole);
            Assert.AreEqual(5 * Math.Sqrt(2), TrimObjectsAction.GetRemovedPart(info).Length, 1e-9, "from the start to the crossing");
            Assert.AreEqual(length - 5 * Math.Sqrt(2), Length(TrimObjectsAction.GetRemainingParts(info)), 1e-9);

            var split = TrimObjectsAction.ComputeTrimInfo(zigzag, pick, null, new ICurve[0], false);
            Assert.IsNotNull(split, "splitting at the self intersection");
            Assert.AreEqual(length, Length(TrimObjectsAction.GetAllParts(split)), 1e-9);
        }

        [TestMethod]
        public void a_curve_without_intersections_is_removed_by_trimming_but_not_split()
        {
            Line line = L(0, 0, 10, 0);
            var info = TrimObjectsAction.ComputeTrimInfo(line, 0.5, null, new ICurve[] { L(0, 5, 10, 5) }, true);
            Assert.IsNotNull(info);
            Assert.IsTrue(info.whole);
            Assert.AreEqual(0, TrimObjectsAction.GetRemainingParts(info).Count, "nothing remains");
            Assert.AreEqual(10.0, TrimObjectsAction.GetRemovedPart(info).Length, 1e-9, "the whole line is shown as removed");
            Assert.IsNull(TrimObjectsAction.ComputeTrimInfo(line, 0.5, null, new ICurve[] { L(0, 5, 10, 5) }, false), "nothing to split");
        }

        [TestMethod]
        public void a_crossing_at_the_seam_of_a_closed_curve_counts()
        {
            // the square starts at (0, 0), where the diagonal enters it; it leaves at (10, 10)
            Polyline square = Poly(true, 0, 0, 10, 0, 10, 10, 0, 10);
            Line diagonal = L(-1, -1, 11, 11);
            double pick = square.PositionOf(new GeoPoint(5, 0, 0));
            var info = TrimObjectsAction.ComputeTrimInfo(square, pick, null, new ICurve[] { diagonal }, true);
            Assert.IsNotNull(info);
            Assert.IsFalse(info.whole);
            Assert.AreEqual(20.0, TrimObjectsAction.GetRemovedPart(info).Length, 1e-9, "the bottom and the right side");
            Assert.AreEqual(20.0, Length(TrimObjectsAction.GetRemainingParts(info)), 1e-9, "the left and the top side");
        }

        [TestMethod]
        public void a_closed_curve_with_one_crossing_is_left_alone()
        {
            Polyline square = Poly(true, 0, 0, 10, 0, 10, 10, 0, 10);
            Assert.IsNull(TrimObjectsAction.ComputeTrimInfo(square, 0.1, null, new ICurve[] { L(5, -5, 5, 5) }, true));
        }

        [TestMethod]
        public void the_stop_curve_beyond_the_end_of_the_trimmed_curve()
        {
            Line line = L(0, 0, 10, 0);
            // the stop curve crosses the extension of the line only: it is not cut there, and as with no intersection
            // at all the line is removed, as the trim tool before 1.10 did
            var info = TrimObjectsAction.ComputeTrimInfo(line, 0.2, L(15, -5, 15, 5), new ICurve[0], true);
            Assert.IsNotNull(info);
            Assert.IsTrue(info.whole);
            Assert.AreEqual(0, TrimObjectsAction.GetRemainingParts(info).Count);
            // the extension of the stop curve counts
            info = TrimObjectsAction.ComputeTrimInfo(line, 0.2, L(5, 1, 5, 5), new ICurve[0], true)!;
            List<ICurve> remaining = TrimObjectsAction.GetRemainingParts(info);
            Assert.AreEqual(1, remaining.Count);
            Assert.AreEqual(5.0, remaining[0].Length, 1e-9);
            AssertPoint(new GeoPoint(10, 0, 0), remaining[0].EndPoint, "keeps the far end");
        }

        [TestMethod]
        public void the_stop_curve_is_kept_when_the_tool_repeats()
        {
            Project project = Project.CreateSimpleProject();
            Model model = project.GetActiveModel();
            Line stop = L(5, -5, 5, 5);
            model.Add(stop);
            var field = typeof(TrimObjectsAction).GetField("stopCurve", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            TrimObjectsAction trim = new TrimObjectsAction(TrimObjectsAction.Mode.SplitToPath);
            field.SetValue(trim, stop);
            TrimObjectsAction repeated = new TrimObjectsAction(trim);
            Assert.AreSame(stop, field.GetValue(repeated), "trim keeps its stop curve");
            Assert.AreEqual(TrimObjectsAction.Mode.SplitToPath, typeof(TrimObjectsAction).GetField("mode", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(repeated));
            model.Remove(stop);
            Assert.IsNull(field.GetValue(new TrimObjectsAction(trim)), "a stop curve which was deleted is dropped");

            model.Add(stop);
            var expandField = typeof(ExpandObjectsAction).GetField("stopCurve", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            ExpandObjectsAction expand = new ExpandObjectsAction(stop);
            Assert.AreSame(stop, expandField.GetValue(new ExpandObjectsAction(expand)), "extend keeps its stop curve");
            Assert.IsNull(typeof(ExpandObjectsAction).GetConstructor(Type.EmptyTypes), "the action stack must take the constructor which keeps it");
            model.Remove(stop);
            Assert.IsNull(expandField.GetValue(new ExpandObjectsAction(expand)), "a stop curve which was deleted is dropped");
        }

        private static (double[], ICurve[]) NoModel(ICurve curve, ProjectedModel.IntersectionMode mode) => (new double[0], new ICurve[0]);

        [TestMethod]
        public void extending_to_the_stop_curve_with_a_distance()
        {
            Line line = L(0, 0, 10, 0);
            Line stop = L(15, -5, 15, 5);
            AssertPoint(new GeoPoint(15, 0, 0), ExpandObjectsAction.ComputeExpandInfo(line, false, stop, 0.0, NoModel)!.newPoint, "up to the stop curve");
            AssertPoint(new GeoPoint(17, 0, 0), ExpandObjectsAction.ComputeExpandInfo(line, false, stop, 2.0, NoModel)!.newPoint, "positive: beyond it");
            AssertPoint(new GeoPoint(13, 0, 0), ExpandObjectsAction.ComputeExpandInfo(line, false, stop, -2.0, NoModel)!.newPoint, "negative: before it");
            Line before = L(-5, -5, -5, 5);
            AssertPoint(new GeoPoint(-7, 0, 0), ExpandObjectsAction.ComputeExpandInfo(line, true, before, 2.0, NoModel)!.newPoint, "the start");
            // the distance is measured perpendicular to the target: a target at 45° moves the end by the distance times √2
            Line oblique = L(10, -5, 20, 5);
            AssertPoint(new GeoPoint(15 + 2 * Math.Sqrt(2), 0, 0), ExpandObjectsAction.ComputeExpandInfo(line, false, oblique, 2.0, NoModel)!.newPoint, "oblique target");
        }

        [TestMethod]
        public void shortening_back_to_the_stop_curve_needs_a_distance()
        {
            Line line = L(0, 0, 10, 0);
            Line stop = L(5, -5, 5, 5);
            Assert.IsNull(ExpandObjectsAction.ComputeExpandInfo(line, false, stop, 0.0, NoModel), "without a distance it only extends");
            AssertPoint(new GeoPoint(4, 0, 0), ExpandObjectsAction.ComputeExpandInfo(line, false, stop, -1.0, NoModel)!.newPoint, "before the stop curve");
            AssertPoint(new GeoPoint(6, 0, 0), ExpandObjectsAction.ComputeExpandInfo(line, false, stop, 1.0, NoModel)!.newPoint, "beyond the stop curve");
        }

        [TestMethod]
        public void extending_to_the_next_model_curve_with_a_distance()
        {
            Line line = L(0, 0, 10, 0);
            Line target = L(15, -5, 15, 5);
            (double[], ICurve[]) Model(ICurve curve, ProjectedModel.IntersectionMode mode)
            {
                Assert.AreEqual(ProjectedModel.IntersectionMode.EndExtension, mode);
                return (new[] { 1.5 }, new ICurve[] { target });
            }
            AssertPoint(new GeoPoint(15, 0, 0), ExpandObjectsAction.ComputeExpandInfo(line, false, null, 0.0, Model)!.newPoint, "up to the curve");
            AssertPoint(new GeoPoint(16, 0, 0), ExpandObjectsAction.ComputeExpandInfo(line, false, null, 1.0, Model)!.newPoint, "beyond it");
            AssertPoint(new GeoPoint(14, 0, 0), ExpandObjectsAction.ComputeExpandInfo(line, false, null, -1.0, Model)!.newPoint, "before it");
        }
        [TestMethod]
        public void extending_an_arc_to_a_line_with_a_distance()
        {
            // a quarter circle of radius 10 around the origin from (10, 0) to (0, 10), counterclockwise
            Ellipse arc = Ellipse.Construct();
            arc.SetArcPlaneCenterRadiusAngles(Plane.XYPlane, GeoPoint.Origin, 10.0, 0.0, Math.PI / 2.0);
            Line stop = L(-5, 0, -5, 20);
            AssertPoint(new GeoPoint(-5, Math.Sqrt(75), 0), ExpandObjectsAction.ComputeExpandInfo(arc, false, stop, 0.0, NoModel)!.newPoint, "up to the line");
            AssertPoint(new GeoPoint(-6, 8, 0), ExpandObjectsAction.ComputeExpandInfo(arc, false, stop, 1.0, NoModel)!.newPoint, "beyond the line");
            AssertPoint(new GeoPoint(-4, Math.Sqrt(84), 0), ExpandObjectsAction.ComputeExpandInfo(arc, false, stop, -1.0, NoModel)!.newPoint, "before the line");
        }

        [TestMethod]
        public void trimming_a_circle_between_two_lines()
        {
            Ellipse circle = Ellipse.Construct();
            circle.SetCirclePlaneCenterRadius(Plane.XYPlane, GeoPoint.Origin, 10.0);
            ICurve[] lines = { L(-20, 5, 20, 5), L(-20, -5, 20, -5) };
            double pick = circle.PositionOf(new GeoPoint(10, 0, 0)); // the right arc between the lines
            var info = TrimObjectsAction.ComputeTrimInfo(circle, pick, null, lines, true)!;
            double arcBetween = 10.0 * 2.0 * Math.PI / 6.0; // from -30° to 30°
            Assert.AreEqual(arcBetween, TrimObjectsAction.GetRemovedPart(info).Length, 1e-9, "the arc between the lines");
            Assert.AreEqual(20.0 * Math.PI - arcBetween, Length(TrimObjectsAction.GetRemainingParts(info)), 1e-9);
            pick = circle.PositionOf(new GeoPoint(-10, 0, 0)); // the left arc, across no seam
            info = TrimObjectsAction.ComputeTrimInfo(circle, pick, null, lines, true)!;
            Assert.AreEqual(arcBetween, TrimObjectsAction.GetRemovedPart(info).Length, 1e-9, "the left arc between the lines");
        }
    }
}
