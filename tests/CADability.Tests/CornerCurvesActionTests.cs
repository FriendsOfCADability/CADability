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
            CollectionAssert.AreEqual(new[] { "ToolsRound.Object", "ToolsCutOff.Length", "ToolsCutOff.Angle", "ToolsCutOff.Method", "ToolsRound.Mode" },
                InputIds(Start(frame, CornerGeometry.Operation.Chamfer)), "inputs of the chamfer");
            (_, _, _, IFrame frame2) = Setup();
            CollectionAssert.AreEqual(new[] { "ToolsRound.Object", "ToolsRound.Radius", "ToolsRound.Mode" },
                InputIds(Start(frame2, CornerGeometry.Operation.Fillet)), "inputs of the fillet");
        }

        [TestMethod]
        public void ChamferAllCornersWithAngleAndUndo()
        {
            (Project project, Model model, Polyline square, IFrame frame) = Setup();
            CornerCurvesAction action = Start(frame, CornerGeometry.Operation.Chamfer);
            Call(action, "SetSize", 2.0);
            Call(action, "SetChamferMethod", (int)CornerGeometry.ChamferMethod.OnFirstCurve);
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
            Call(action, "SetChamferMethod", (int)CornerGeometry.ChamferMethod.Bisector);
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
            Call(action, "SetChamferMethod", (int)CornerGeometry.ChamferMethod.OnFirstCurve);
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
    }
}
