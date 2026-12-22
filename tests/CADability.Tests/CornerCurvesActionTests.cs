using System.Reflection;
using CADability.Actions;
using CADability.GeoObject;
using Path = CADability.GeoObject.Path;

namespace CADability.Tests
{
    /// <summary>
    /// The interactive corner tool (<see cref="CornerCurvesAction"/>) started on an action stack of a frame without views
    /// (<see cref="ModifyShellActionTests.FakeFrame"/>): the chamfer has the inputs for the angle and the method again,
    /// the values reach the geometry, and the result replaces the picked object in one undo step.
    /// </summary>
    [TestClass]
    public class CornerCurvesActionTests
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static (Project project, Model model, Polyline square, IFrame frame) Setup()
        {
            Project project = Project.CreateSimpleProject();
            Model model = project.GetActiveModel();
            Polyline square = Polyline.Construct();
            square.SetPoints(new[] { new GeoPoint(0, 0, 0), new GeoPoint(10, 0, 0), new GeoPoint(10, 10, 0), new GeoPoint(0, 10, 0) }, true);
            model.Add(square);
            project.Undo.Clear();
            IFrame frame = DispatchProxy.Create<IFrame, ModifyShellActionTests.FakeFrame>();
            ((ModifyShellActionTests.FakeFrame)(object)frame).Project = project;
            return (project, model, square, frame);
        }

        private static CornerCurvesAction Start(IFrame frame, CornerGeometry.Operation operation)
        {
            CornerCurvesAction action = new CornerCurvesAction(operation, CornerCurvesAction.Mode.AllCorners);
            ActionStack stack = new ActionStack(frame);
            stack.SetAction(action);
            Assert.AreSame(action, stack.ActiveAction);
            action.OverrideDrawingPlane = Plane.XYPlane;
            return action;
        }

        private static CornerCurvesAction StartSingle(IFrame frame, CornerGeometry.Operation operation)
        {
            CornerCurvesAction action = new CornerCurvesAction(operation, CornerCurvesAction.Mode.SingleCorner);
            ActionStack stack = new ActionStack(frame);
            stack.SetAction(action);
            action.OverrideDrawingPlane = Plane.XYPlane;
            return action;
        }

        /// <summary>Points at (x, y) from above, as a mouse move over the curves in a top view does.</summary>
        private static void PointAt(CornerCurvesAction action, double x, double y, params ICurve[] curvesUnderCursor)
        {
            typeof(CornerCurvesAction).GetField("singleCurves", Any)!.SetValue(action, curvesUnderCursor);
            typeof(CornerCurvesAction).GetField("singleBeam", Any)!.SetValue(action, new Axis(new GeoPoint(x, y, 10), -GeoVector.ZAxis));
            Call(action, "Recompute");
        }

        private static Line AddLine(Model model, double x1, double y1, double x2, double y2)
        {
            Line line = Line.Construct();
            line.SetTwoPoints(new GeoPoint(x1, y1, 0), new GeoPoint(x2, y2, 0));
            model.Add(line);
            return line;
        }

        private static object Call(CornerCurvesAction action, string method, params object[] args)
            => typeof(CornerCurvesAction).GetMethod(method, Any)!.Invoke(action, args)!;

        private static string[] InputIds(CornerCurvesAction action)
        {
            object[] inputs = (object[])typeof(ConstructAction).GetField("InputDefinitions", Any)!.GetValue(action)!;
            return inputs.Select(i => (string)i.GetType().GetField("ResourceId", Any)!.GetValue(i)!).ToArray();
        }

        [TestMethod]
        public void ChamferHasAngleAndMethodAndFilletHasNot()
        {
            (_, _, _, IFrame frame) = Setup();
            CollectionAssert.AreEqual(new[] { "ToolsRound.Object", "ToolsCutOff.Object2", "ToolsCutOff.Length", "ToolsCutOff.Angle", "ToolsCutOff.Method", "ToolsRound.Mode" },
                InputIds(Start(frame, CornerGeometry.Operation.Chamfer)), "inputs of the chamfer");
            (_, _, _, IFrame frame2) = Setup();
            CollectionAssert.AreEqual(new[] { "ToolsRound.Object", "ToolsRound.Object2", "ToolsRound.Radius", "ToolsRound.Mode" },
                InputIds(Start(frame2, CornerGeometry.Operation.Fillet)), "inputs of the fillet");
        }

        [TestMethod]
        public void ChamferAllCornersWithAngleAndUndo()
        {
            (Project project, Model model, Polyline square, IFrame frame) = Setup();
            CornerCurvesAction action = Start(frame, CornerGeometry.Operation.Chamfer);
            Call(action, "SetSize", 2.0);
            Call(action, "SetChamferMethod", 0 /* on first curve */);
            Assert.IsTrue((bool)Call(action, "SetChamferAngle", new Angle(30.0 * Math.PI / 180.0)), "30° is a valid angle");
            Assert.IsFalse((bool)Call(action, "SetChamferAngle", new Angle(0.0)), "0° only works along the bisector");
            Assert.IsTrue((bool)Call(action, "MouseOverCorners", null!, new ICurve[] { square }, true), "the square can be chamfered");
            action.OnDone();

            Assert.AreEqual(1, model.Count, "the chamfered outline replaces the square");
            Path path = model[0] as Path;
            Assert.IsNotNull(path, "the result is a path");
            Assert.IsTrue(path.IsClosed, "still closed");
            Assert.AreEqual(8, path.Count, "four shortened sides and four chamfers");
            double tan30 = Math.Tan(30.0 * Math.PI / 180.0);
            Assert.AreEqual(4 * (10.0 - 2.0 - 2.0 * tan30) + 4 * Math.Sqrt(4.0 + 4.0 * tan30 * tan30), path.Length, 1e-9, "length of the outline");

            Assert.IsTrue(project.Undo.UndoLastStep(), "one undo step");
            Assert.AreEqual(1, model.Count);
            Assert.AreSame(square, model[0], "undo restores the square");
        }

        [TestMethod]
        public void ChamferAlongTheBisectorAllowsAngleZero()
        {
            (_, Model model, Polyline square, IFrame frame) = Setup();
            CornerCurvesAction action = Start(frame, CornerGeometry.Operation.Chamfer);
            Call(action, "SetSize", 1.0);
            Call(action, "SetChamferMethod", 2 /* bisector */);
            Assert.IsTrue((bool)Call(action, "SetChamferAngle", new Angle(0.0)), "0° is the symmetric chamfer along the bisector");
            Assert.IsTrue((bool)Call(action, "MouseOverCorners", null!, new ICurve[] { square }, true), "the square can be chamfered");
            action.OnDone();
            Path path = (Path)model[0];
            foreach (ICurve chamfer in ((ICurve)path).SubCurves.Where(c => Math.Abs(c.StartDirection.x) > 1e-6 && Math.Abs(c.StartDirection.y) > 1e-6))
                Assert.AreEqual(2.0, chamfer.Length, 1e-9, "a chamfer 1 from the corner of a right angle is 2 long");
        }

        [TestMethod]
        public void ChamferOfTwoCrossingLines()
        {
            (Project project, Model model, Polyline square, IFrame frame) = Setup();
            model.Remove(square);
            Line horizontal = AddLine(model, -5, 0, 10, 0);
            Line vertical = AddLine(model, 5, -5, 5, 10);
            project.Undo.Clear();
            CornerCurvesAction action = StartSingle(frame, CornerGeometry.Operation.Chamfer);
            Call(action, "SetSize", 2.0);
            Call(action, "SetChamferMethod", 0 /* on first curve */);
            Call(action, "SetChamferAngle", new Angle(45.0 * Math.PI / 180.0));
            // in the upper left quadrant of the crossing, closer to the horizontal line
            PointAt(action, 4.0, 0.5, horizontal, vertical);
            action.OnDone();

            Assert.AreEqual(1, model.Count, "the two lines are joined by the chamfer");
            Path path = (Path)model[0];
            Assert.AreEqual(3, path.Count, "line, chamfer, line");
            Assert.AreEqual(8.0 + 2.0 * Math.Sqrt(2.0) + 8.0, path.Length, 1e-9, "the parts beyond the crossing are gone");
            Assert.IsTrue(path.StartPoint == new GeoPoint(-5, 0, 0) || path.EndPoint == new GeoPoint(-5, 0, 0), "keeps the left part");
            Assert.IsTrue(path.StartPoint == new GeoPoint(5, 10, 0) || path.EndPoint == new GeoPoint(5, 10, 0), "keeps the upper part");
            Assert.IsTrue(project.Undo.UndoLastStep(), "one undo step");
            Assert.AreEqual(2, model.Count, "undo restores both lines");
        }

        [TestMethod]
        public void FilletOfTwoLinesThatDoNotMeet()
        {
            (Project project, Model model, Polyline square, IFrame frame) = Setup();
            model.Remove(square);
            Line horizontal = AddLine(model, 0, 0, 8, 0);
            Line vertical = AddLine(model, 10, 2, 10, 10);
            project.Undo.Clear();
            CornerCurvesAction action = StartSingle(frame, CornerGeometry.Operation.Fillet);
            Call(action, "SetSize", 1.0);
            PointAt(action, 9.5, 0.5, horizontal, vertical);
            action.OnDone();

            Assert.AreEqual(1, model.Count, "the two lines are extended and joined by the fillet");
            Path path = (Path)model[0];
            Assert.AreEqual(3, path.Count, "line, arc, line");
            Assert.AreEqual(9.0 + Math.PI / 2.0 + 9.0, path.Length, 1e-9, "both lines are extended up to the fillet");
        }
        // ---- what the corner tools before 1.10 could do (#684) ----------------------------------------------------

        /// <summary>Picks <paramref name="first"/> at (x1, y1) and, in the second step, <paramref name="second"/> at (x2, y2).</summary>
        private static void PickTwo(CornerCurvesAction action, ICurve first, double x1, double y1, ICurve second, double x2, double y2)
        {
            typeof(CornerCurvesAction).GetField("firstCurve", Any)!.SetValue(action, first);
            typeof(CornerCurvesAction).GetField("firstBeam", Any)!.SetValue(action, new Axis(new GeoPoint(x1, y1, 10), -GeoVector.ZAxis));
            typeof(CornerCurvesAction).GetField("secondCurve", Any)!.SetValue(action, second);
            typeof(CornerCurvesAction).GetField("secondBeam", Any)!.SetValue(action, new Axis(new GeoPoint(x2, y2, 10), -GeoVector.ZAxis));
            Call(action, "Recompute");
        }

        private static Path PathOf(params ICurve[] curves)
        {
            Path path = Path.Construct();
            path.Set(curves);
            return path;
        }

        private static Polyline AddPolyline(Model model, bool closed, params double[] xy)
        {
            GeoPoint[] points = new GeoPoint[xy.Length / 2];
            for (int i = 0; i < points.Length; i++) points[i] = new GeoPoint(xy[2 * i], xy[2 * i + 1], 0);
            Polyline polyline = Polyline.Construct();
            polyline.SetPoints(points, closed);
            model.Add(polyline);
            return polyline;
        }

        private static void AssertEnds(ICurve curve, GeoPoint a, GeoPoint b, string message)
        {
            bool forward = (curve.StartPoint | a) < 1e-9 && (curve.EndPoint | b) < 1e-9;
            bool backward = (curve.StartPoint | b) < 1e-9 && (curve.EndPoint | a) < 1e-9;
            Assert.IsTrue(forward || backward, $"{message}: runs from {curve.StartPoint} to {curve.EndPoint}");
        }

        [TestMethod]
        public void FilletBetweenAMiddleSegmentOfAPolylineAndALine()
        {
            (Project project, Model model, Polyline square, IFrame frame) = Setup();
            model.Remove(square);
            Polyline step = AddPolyline(model, false, 0, 0, 10, 0, 10, 10, 20, 10);
            Line line = AddLine(model, 0, 5, 15, 5); // crosses the middle segment at (10, 5)
            project.Undo.Clear();
            CornerCurvesAction action = StartSingle(frame, CornerGeometry.Operation.Fillet);
            Call(action, "SetSize", 1.0);
            PointAt(action, 9.0, 6.0, step, line); // above the line, left of the middle segment
            Assert.IsNotNull(typeof(CornerCurvesAction).GetField("pendingCorner", Any)!.GetValue(action), "a corner at the middle segment");
            action.OnDone();

            Assert.AreEqual(1, model.Count, "the line and the polyline are joined");
            Path path = (Path)model[0];
            Assert.AreEqual(9.0 + Math.PI / 2.0 + 4.0 + 10.0, path.Length, 1e-9, "the parts beyond the crossing are gone");
            AssertEnds(path, new GeoPoint(0, 5, 0), new GeoPoint(20, 10, 0), "keeps the left part of the line and the upper part of the polyline");
            Assert.IsTrue(project.Undo.UndoLastStep());
            Assert.AreEqual(2, model.Count, "undo restores both");
        }

        [TestMethod]
        public void FilletAtASelfIntersectionCutsTheLoopOffOrKeepsIt()
        {
            foreach (bool keepLoop in new[] { false, true })
            {
                (Project project, Model model, Polyline square, IFrame frame) = Setup();
                model.Remove(square);
                // the first and the last segment cross at (5, 5); the loop runs over (10, 10) and (10, 0)
                Polyline zigzag = AddPolyline(model, false, 0, 0, 10, 10, 10, 0, 0, 10);
                project.Undo.Clear();
                CornerCurvesAction action = StartSingle(frame, CornerGeometry.Operation.Fillet);
                Call(action, "SetSize", 1.0);
                PointAt(action, keepLoop ? 6.0 : 4.0, 5.0, zigzag); // inside the loop, or between the start and the end
                action.OnDone();

                Assert.AreEqual(1, model.Count);
                Path path = (Path)model[0];
                double arm = 5.0 * Math.Sqrt(2.0) - 1.0; // a fillet of radius 1 at a right angle takes 1 off each arm
                if (keepLoop)
                {
                    Assert.IsTrue(path.IsClosed, "only the loop remains, closed by the fillet");
                    Assert.AreEqual(arm + 10.0 + arm + Math.PI / 2.0, path.Length, 1e-9);
                }
                else
                {
                    Assert.IsFalse(path.IsClosed);
                    Assert.AreEqual(arm + Math.PI / 2.0 + arm, path.Length, 1e-9, "the loop is cut off");
                    AssertEnds(path, new GeoPoint(0, 0, 0), new GeoPoint(0, 10, 0), "from the start to the end");
                }
            }
        }

        [TestMethod]
        public void AnExistingFilletGetsANewRadiusOrIsRemovedWithRadiusZero()
        {
            foreach (double radius in new[] { 2.0, 0.0 })
            {
                (Project project, Model model, Polyline square, IFrame frame) = Setup();
                model.Remove(square);
                Line l1 = Line.Construct(); l1.SetTwoPoints(new GeoPoint(0, 0, 0), new GeoPoint(9, 0, 0));
                Ellipse arc = Ellipse.Construct(); arc.SetArcPlaneCenterRadiusAngles(Plane.XYPlane, new GeoPoint(9, 1, 0), 1.0, -Math.PI / 2.0, Math.PI / 2.0);
                Line l2 = Line.Construct(); l2.SetTwoPoints(new GeoPoint(10, 1, 0), new GeoPoint(10, 10, 0));
                Path rounded = PathOf(l1, arc, l2);
                model.Add(rounded);
                project.Undo.Clear();
                CornerCurvesAction action = StartSingle(frame, CornerGeometry.Operation.Fillet);
                Call(action, "SetSize", radius);
                GeoPoint onArc = arc.PointAt(0.5);
                PointAt(action, onArc.x, onArc.y, rounded);
                action.OnDone();

                Assert.AreEqual(1, model.Count);
                Path path = (Path)model[0];
                if (radius > 0) Assert.AreEqual(8.0 + Math.PI + 8.0, path.Length, 1e-9, "the fillet of radius 1 is replaced by one of radius 2");
                else
                {
                    Assert.AreEqual(20.0, path.Length, 1e-9, "the fillet is removed, the corner is sharp");
                    Assert.AreEqual(2, path.Count, "two lines");
                }
                AssertEnds(path, new GeoPoint(0, 0, 0), new GeoPoint(10, 10, 0), "the ends stay");
            }
        }

        [TestMethod]
        public void FilletOfRadiusZeroTrimsTwoCrossingLinesToTheirCorner()
        {
            (Project project, Model model, Polyline square, IFrame frame) = Setup();
            CornerCurvesAction action = StartSingle(frame, CornerGeometry.Operation.Fillet);
            Call(action, "SetSize", 0.0);
            PointAt(action, 0.5, 0.5, square);
            Assert.IsNull(typeof(CornerCurvesAction).GetField("pendingCorner", Any)!.GetValue(action), "a corner which is sharp already stays as it is");

            model.Remove(square);
            Line horizontal = AddLine(model, -5, 0, 10, 0);
            Line vertical = AddLine(model, 5, -5, 5, 10);
            project.Undo.Clear();
            action = StartSingle(frame, CornerGeometry.Operation.Fillet);
            Call(action, "SetSize", 0.0);
            PointAt(action, 4.0, 1.0, horizontal, vertical);
            action.OnDone();
            Assert.AreEqual(1, model.Count);
            Path path = (Path)model[0];
            Assert.AreEqual(20.0, path.Length, 1e-9);
            AssertEnds(path, new GeoPoint(-5, 0, 0), new GeoPoint(5, 10, 0), "the left and the upper part meet at the crossing");
        }

        [TestMethod]
        public void FilletOfAnArcAndALineWhichMeetOnlyWhenExtended()
        {
            (Project project, Model model, Polyline square, IFrame frame) = Setup();
            model.Remove(square);
            Ellipse arc = Ellipse.Construct(); // radius 5 around the origin from (5, 0) to (0, 5), counterclockwise
            arc.SetArcPlaneCenterRadiusAngles(Plane.XYPlane, GeoPoint.Origin, 5.0, 0.0, Math.PI / 2.0);
            model.Add(arc);
            Line line = AddLine(model, -10, 3, -6, 3); // its extension meets the circle at (-4, 3)
            project.Undo.Clear();
            CornerCurvesAction action = StartSingle(frame, CornerGeometry.Operation.Fillet);
            Call(action, "SetSize", 0.0);
            PointAt(action, -4.5, 3.5, arc, line);
            action.OnDone();
            Assert.AreEqual(1, model.Count, "the arc and the line are both extended to where they meet");
            Path path = (Path)model[0];
            AssertEnds(path, new GeoPoint(5, 0, 0), new GeoPoint(-10, 3, 0), "the far ends stay");
            double sweep = Math.PI - Math.Atan2(3.0, 4.0); // up to (-4, 3)
            Assert.AreEqual(5.0 * sweep + 6.0, path.Length, 1e-9, "the arc along its circle, the line along its direction");
        }

        [TestMethod]
        public void ChamferOfTwoCurvesPickedOneAfterTheOther()
        {
            foreach (bool horizontalFirst in new[] { true, false })
            {
                (Project project, Model model, Polyline square, IFrame frame) = Setup();
                model.Remove(square);
                Line horizontal = AddLine(model, -5, 0, 10, 0);
                Line vertical = AddLine(model, 5, -5, 5, 10);
                project.Undo.Clear();
                CornerCurvesAction action = StartSingle(frame, CornerGeometry.Operation.Chamfer);
                Call(action, "SetSize", 2.0);
                Call(action, "SetChamferMethod", 0 /* on first curve */);
                Call(action, "SetChamferAngle", new Angle(30.0 * Math.PI / 180.0));
                // the right part of the horizontal and the lower part of the vertical line, wherever the corner is; the
                // middle of the two picks is closer to the vertical line, so only the order of the picks decides
                if (horizontalFirst) PickTwo(action, horizontal, 6.0, 0.0, vertical, 5.0, -4.5);
                else PickTwo(action, vertical, 5.0, -4.5, horizontal, 6.0, 0.0);
                action.OnDone();

                Assert.AreEqual(1, model.Count);
                Path path = (Path)model[0];
                AssertEnds(path, new GeoPoint(10, 0, 0), new GeoPoint(5, -5, 0), "keeps the picked parts");
                Assert.AreEqual(3, path.Count, "line, chamfer, line");
                Line chamfer = (Line)path.Curve(1);
                GeoPoint onFirst = horizontalFirst ? new GeoPoint(7, 0, 0) : new GeoPoint(5, -2, 0);
                Assert.IsTrue((chamfer.StartPoint | onFirst) < 1e-9 || (chamfer.EndPoint | onFirst) < 1e-9,
                    $"the length 2 is on the curve picked first: {chamfer.StartPoint} {chamfer.EndPoint}");
            }
        }

        [TestMethod]
        public void APathPickedTwiceIsClosedBetweenItsFirstAndLastSegment()
        {
            (Project project, Model model, Polyline square, IFrame frame) = Setup();
            model.Remove(square);
            Polyline open = AddPolyline(model, false, 0, 8, 0, 0, 10, 0, 3, 10);
            project.Undo.Clear();
            CornerCurvesAction action = StartSingle(frame, CornerGeometry.Operation.Fillet);
            Call(action, "SetSize", 0.0);
            PickTwo(action, open, 0.0, 6.0, open, 5.0, 7.0);
            action.OnDone();
            Assert.AreEqual(1, model.Count);
            ICurve closed = (ICurve)model[0];
            Assert.IsTrue(closed.IsClosed, "the first and the last segment meet at (0, 100/7)");
            double top = 100.0 / 7.0;
            Assert.AreEqual(top + 10.0 + Math.Sqrt(100.0 + top * top), closed.Length, 1e-9);
        }

        [TestMethod]
        public void AllCornersOfAPolylineTakeTheCurvesAttachedToIt()
        {
            Project project = Project.CreateSimpleProject();
            Model model = project.GetActiveModel();
            Polyline open = AddPolyline(model, false, 0, 0, 10, 0, 10, 10);
            Line attached = AddLine(model, 10, 10, 0, 10);
            Assert.IsTrue(CornerCurvesAction.GetChain(open, model, new Projection(Projection.StandardProjection.FromTop),
                out List<ICurve> segments, out bool closed, out List<IGeoObject> originals));
            Assert.AreEqual(3, segments.Count, "the two segments of the polyline and the line");
            Assert.IsFalse(closed);
            CollectionAssert.AreEquivalent(new IGeoObject[] { open, attached }, originals, "both are replaced by the result");

            Polyline alone = AddPolyline(model, true, 20, 0, 30, 0, 30, 10);
            Assert.IsTrue(CornerCurvesAction.GetChain(alone, model, new Projection(Projection.StandardProjection.FromTop),
                out segments, out closed, out originals));
            Assert.AreEqual(3, segments.Count);
            Assert.IsTrue(closed);
            CollectionAssert.AreEqual(new IGeoObject[] { alone }, originals);
        }
    }
}
