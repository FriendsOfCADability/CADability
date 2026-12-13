using System.Reflection;
using CADability.Actions;
using CADability.GeoObject;
using CADability.UserInterface;

namespace CADability.Tests
{
    /// <summary>
    /// The interactive actions for the modelling functions of the kernel: fillet (<see cref="Constr3DFillet"/>), chamfer
    /// (<see cref="Constr3DChamfer"/>), push/pull (<see cref="Constr3DPushPull"/>) and hollowing out (<see cref="Constr3DMakeHollow"/>).
    /// Each action is started on an action stack of a frame without views, as the context menu of a selection starts it
    /// (the edges or faces preselected), gets its value as from the input, and is finished as with the Enter key. The solid
    /// in the model must then have the expected volume, and one undo step must restore the original solid.
    /// </summary>
    [TestClass]
    public class ModifyShellActionTests
    {
        /// <summary>
        /// Implements IFrame and the interfaces it returns (the view, the control center, its property pages): Project returns
        /// the project, AllViews no views, settings their default value, a method that returns an interface a fake of that
        /// interface (the same one on each call), everything else the default value of the return type.
        /// </summary>
        public class FakeFrame : DispatchProxy
        {
            public Project Project;
            public CADability.Actions.Action StartedAction; // the argument of the last call of SetAction
            private readonly Dictionary<string, object> fakes = new Dictionary<string, object>();
            private static readonly MethodInfo create = typeof(DispatchProxy).GetMethod(nameof(DispatchProxy.Create), 2, Type.EmptyTypes);
            protected override object Invoke(MethodInfo targetMethod, object[] args)
            {
                if (targetMethod.Name == "get_Project") return Project;
                if (targetMethod.Name == "get_AllViews") return new IView[0];
                if (targetMethod.Name == "SetAction") StartedAction = args[0] as CADability.Actions.Action;
                Type ret = targetMethod.ReturnType;
                if (ret == typeof(void)) return null;
                if (args != null && args.Length == 2 && args[1] != null && ret.IsInstanceOfType(args[1])) return args[1];
                if (ret.IsInterface)
                {
                    if (!fakes.TryGetValue(targetMethod.Name, out object fake))
                    {
                        fake = create.MakeGenericMethod(ret, typeof(FakeFrame)).Invoke(null, null);
                        ((FakeFrame)fake).Project = Project;
                        fakes[targetMethod.Name] = fake;
                    }
                    return fake;
                }
                return ret.IsValueType ? Activator.CreateInstance(ret) : null;
            }
        }

        private static (Project project, Model model, Solid box, IFrame frame) Setup()
        {
            Project project = Project.CreateSimpleProject();
            Model model = project.GetActiveModel();
            Solid box = Make3D.MakeBox(GeoPoint.Origin, 10 * GeoVector.XAxis, 10 * GeoVector.YAxis, 10 * GeoVector.ZAxis);
            model.Add(box);
            project.Undo.Clear();
            IFrame frame = DispatchProxy.Create<IFrame, FakeFrame>();
            ((FakeFrame)(object)frame).Project = project;
            return (project, model, box, frame);
        }

        /// <summary>Starts the action like <see cref="IFrame.SetAction"/> does.</summary>
        private static void Start(IFrame frame, CADability.Actions.Action action)
        {
            ActionStack stack = new ActionStack(frame);
            stack.SetAction(action);
            Assert.AreSame(action, stack.ActiveAction);
        }

        /// <summary>The edge of the box along the x-axis at y = 0, z = 0.</summary>
        private static Edge BottomFrontEdge(Solid box)
        {
            return box.Shells[0].Edges.Single(e => e.Curve3D is Line line && Math.Abs(line.StartDirection.x) > 0.5
                && Math.Abs(line.StartPoint.y) < 1e-6 && Math.Abs(line.StartPoint.z) < 1e-6);
        }

        private static Face TopFace(Solid box)
        {
            return box.Shells[0].Faces.Single(f => f.Surface is PlaneSurface && f.GetExtent(0.0).Zmin > 10 - 1e-6);
        }

        private static Solid TheSolid(Model model)
        {
            Assert.AreEqual(1, model.Count, "the model contains exactly one object");
            Solid solid = model[0] as Solid;
            Assert.IsNotNull(solid, "the object in the model is a solid");
            return solid;
        }

        private static void AssertUndoRestoresTheBox(Project project, Model model, Solid box, Shell originalShell)
        {
            Assert.IsTrue(project.Undo.UndoLastStep(), "one undo step");
            Solid solid = TheSolid(model);
            Assert.AreSame(box, solid, "the original solid is in the model again");
            Assert.AreSame(originalShell, solid.Shells[0], "the original shell is restored");
            Assert.AreEqual(1000.0, solid.Volume(1e-4), 1e-6);
        }

        [TestMethod]
        public void the_fillet_action_rounds_a_box_edge_and_undo_restores_it()
        {
            (Project project, Model model, Solid box, IFrame frame) = Setup();
            Shell original = box.Shells[0];
            Constr3DFillet action = new Constr3DFillet(new[] { BottomFrontEdge(box) });
            Start(frame, action);
            action.Radius = 2.0;
            action.OnDone();

            // a quarter of the square 2 x 2 minus the quarter circle is removed along the edge of length 10
            double expected = 1000.0 - (4.0 - Math.PI) * 10.0;
            Solid rounded = TheSolid(model);
            Assert.AreSame(box, rounded, "the solid keeps its identity, only its shell is replaced");
            Assert.AreNotSame(original, rounded.Shells[0]);
            Assert.AreEqual(expected, rounded.Volume(1e-4), 1e-4 * expected);
            Assert.IsTrue(rounded.Shells[0].Faces.Any(f => f.Surface is CylindricalSurface), "the fillet is a cylinder");

            AssertUndoRestoresTheBox(project, model, box, original);
        }

        [TestMethod]
        public void the_fillet_action_rounds_all_edges_of_a_face_at_once()
        {
            (Project project, Model model, Solid box, IFrame frame) = Setup();
            Shell original = box.Shells[0];
            Constr3DFillet action = new Constr3DFillet(TopFace(box).AllEdges);
            Start(frame, action);
            action.Radius = 1.0;
            action.OnDone();

            // four edges of length 10: each removes (1 - pi/4) * 10 minus the overlap at the four corners
            Solid rounded = TheSolid(model);
            double volume = rounded.Volume(1e-4);
            Assert.IsTrue(volume < 1000.0 - 4 * (1.0 - Math.PI / 4) * 8.0 && volume > 1000.0 - 4 * (1.0 - Math.PI / 4) * 10.0, $"volume {volume}");

            AssertUndoRestoresTheBox(project, model, box, original);
        }

        [TestMethod]
        public void the_chamfer_action_bevels_a_box_edge_and_undo_restores_it()
        {
            (Project project, Model model, Solid box, IFrame frame) = Setup();
            Shell original = box.Shells[0];
            Constr3DChamfer action = new Constr3DChamfer(new[] { BottomFrontEdge(box) });
            Start(frame, action);
            action.Length1 = 2.0;
            action.OnDone();

            double expected = 1000.0 - 0.5 * 2.0 * 2.0 * 10.0;
            Solid chamfered = TheSolid(model);
            Assert.AreEqual(expected, chamfered.Volume(1e-4), 1e-6 * expected);
            Assert.AreEqual(7, chamfered.Shells[0].Faces.Length, "the box has one more face");

            AssertUndoRestoresTheBox(project, model, box, original);
        }

        [TestMethod]
        public void the_chamfer_action_measures_the_first_distance_on_the_reference_face()
        {
            (Project project, Model model, Solid box, IFrame frame) = Setup();
            Edge edge = BottomFrontEdge(box);
            Constr3DChamfer action = new Constr3DChamfer(new[] { edge });
            Assert.IsNotNull(action.ReferenceFace, "a single edge has a common face");
            Face reference = action.ReferenceFace;
            Start(frame, action);
            action.Length1 = 2.0;
            action.Length2 = 3.0;
            action.OnDone();

            double expected = 1000.0 - 0.5 * 2.0 * 3.0 * 10.0;
            Solid chamfered = TheSolid(model);
            Assert.AreEqual(expected, chamfered.Volume(1e-4), 1e-6 * expected);
            // the reference face is the bottom (z = 0) or the front (y = 0) face: the chamfer takes 2 from it, 3 from the other one
            bool referenceIsBottom = reference.GetExtent(0.0).Zmax < 1e-6;
            Face bottom = chamfered.Shells[0].Faces.Single(f => f.Surface is PlaneSurface && f.GetExtent(0.0).Zmax < 1e-6);
            Assert.AreEqual(referenceIsBottom ? 2.0 : 3.0, bottom.GetExtent(0.0).Ymin, 1e-6);
        }

        [TestMethod]
        public void the_push_pull_action_moves_the_top_face_and_undo_restores_it()
        {
            (Project project, Model model, Solid box, IFrame frame) = Setup();
            Shell original = box.Shells[0];
            Constr3DPushPull action = new Constr3DPushPull(new[] { TopFace(box) });
            Start(frame, action);
            action.Distance = 5.0;
            action.OnDone();

            Solid pulled = TheSolid(model);
            Assert.AreEqual(1500.0, pulled.Volume(1e-4), 1e-6 * 1500.0);
            Assert.AreEqual(15.0, pulled.GetExtent(0.0).Zmax, 1e-9);

            AssertUndoRestoresTheBox(project, model, box, original);
        }

        [TestMethod]
        public void the_push_pull_action_pushes_with_a_negative_distance()
        {
            (Project project, Model model, Solid box, IFrame frame) = Setup();
            Constr3DPushPull action = new Constr3DPushPull(new[] { TopFace(box) });
            Start(frame, action);
            action.Distance = -3.0;
            action.OnDone();

            Assert.AreEqual(700.0, TheSolid(model).Volume(1e-4), 1e-6 * 700.0);
        }

        /// <summary>
        /// Clicks <paramref name="objects"/> in the view while <paramref name="input"/> is active, as
        /// <c>GeoObjectInput.OnMouse</c> does: the handler of the action is called with up = true, and an input that takes a
        /// single object is fixed when the handler accepts it.
        /// </summary>
        private static void Click(object action, string handler, string input, params IGeoObject[] objects)
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            ConstructAction.GeoObjectInput geoObjectInput = (ConstructAction.GeoObjectInput)action.GetType().GetField(input, any)!.GetValue(action)!;
            bool accepted = (bool)action.GetType().GetMethod(handler, any)!.Invoke(action, new object[] { geoObjectInput, objects, true })!;
            Assert.IsTrue(accepted, handler + " accepts the click");
            if (!geoObjectInput.MultipleInput) geoObjectInput.Fixed = true;
        }

        /// <summary>
        /// After the objects have been picked with the mouse, only the value input is left: no object input may still demand
        /// input, otherwise Enter in the value field goes back to that input instead of finishing the action. Flächen
        /// verschieben (push/pull) did that: its face input takes several faces and was never fixed or optional, so the
        /// action could not be finished interactively.
        /// </summary>
        [TestMethod]
        [DataRow("fillet")]
        [DataRow("chamfer")]
        [DataRow("pushpull")]
        [DataRow("hollow")]
        public void after_picking_with_the_mouse_only_the_value_is_left(string which)
        {
            (Project project, Model model, Solid box, IFrame frame) = Setup();
            ConstructAction action;
            switch (which)
            {
                case "fillet":
                    action = new Constr3DFillet();
                    Start(frame, action);
                    Click(action, "OnMouseOverEdges", "geoObjectInput", BottomFrontEdge(box).Curve3D as IGeoObject);
                    break;
                case "chamfer":
                    action = new Constr3DChamfer();
                    Start(frame, action);
                    Click(action, "OnMouseOverFace", "faceInput", BottomFrontEdge(box).PrimaryFace);
                    Click(action, "OnMouseOverEdges", "edgesInput", BottomFrontEdge(box).Curve3D as IGeoObject);
                    break;
                case "pushpull":
                    action = new Constr3DPushPull();
                    Start(frame, action);
                    Click(action, "OnMouseOverFaces", "facesInput", TopFace(box));
                    break;
                default:
                    action = new Constr3DMakeHollow();
                    Start(frame, action);
                    Click(action, "OnMouseOverSolid", "solidInput", box);
                    break;
            }
            foreach (FieldInfo field in action.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
                .Where(f => f.FieldType == typeof(ConstructAction.GeoObjectInput)))
            {
                ConstructAction.GeoObjectInput input = (ConstructAction.GeoObjectInput)field.GetValue(action)!;
                Assert.IsTrue(input.Fixed || input.Optional, field.Name + " still demands input");
            }
        }

        /// <summary>
        /// The hollow action as the user drives it: click the solid, click the top face as an opening, enter the wall
        /// thickness.
        /// </summary>
        [TestMethod]
        public void the_hollow_action_opens_a_face_picked_with_the_mouse()
        {
            (Project project, Model model, Solid box, IFrame frame) = Setup();
            Constr3DMakeHollow action = new Constr3DMakeHollow();
            Start(frame, action);
            Click(action, "OnMouseOverSolid", "solidInput", box);
            Click(action, "OnMouseOverOpenFaces", "openFacesInput", TopFace(box));
            action.WallThickness = 1.0;
            action.OnDone();
            Assert.AreEqual(1000.0 - 8.0 * 8.0 * 9.0, TheSolid(model).Volume(1e-4), 1e-6 * 1000.0);
        }

        [TestMethod]
        public void the_hollow_action_opens_the_top_face_and_undo_restores_it()
        {
            (Project project, Model model, Solid box, IFrame frame) = Setup();
            Shell original = box.Shells[0];
            Constr3DMakeHollow action = new Constr3DMakeHollow(new[] { TopFace(box) });
            Start(frame, action);
            action.WallThickness = 1.0;
            action.OnDone();

            // the pocket [1, 9] x [1, 9] x [1, 10] is removed
            double expected = 1000.0 - 8.0 * 8.0 * 9.0;
            Solid hollow = TheSolid(model);
            Assert.AreEqual(expected, hollow.Volume(1e-4), 1e-6 * expected);

            AssertUndoRestoresTheBox(project, model, box, original);
        }

        [TestMethod]
        public void the_hollow_action_without_openings_makes_a_cavity()
        {
            (Project project, Model model, Solid box, IFrame frame) = Setup();
            Constr3DMakeHollow action = new Constr3DMakeHollow(box);
            Start(frame, action);
            action.WallThickness = 1.0;
            action.OnDone();

            double expected = 1000.0 - 8.0 * 8.0 * 8.0;
            Assert.AreEqual(expected, TheSolid(model).Volume(1e-4), 1e-6 * expected);
        }

        /// <summary>
        /// A solid hollowed out without openings is a solid with a cavity (a second shell), as Solid.Subtract makes it, not a
        /// single shell whose inner part is not connected to the hull.
        /// </summary>
        [TestMethod]
        public void the_hollow_action_without_openings_makes_a_solid_with_a_cavity_shell()
        {
            (Project project, Model model, Solid box, IFrame frame) = Setup();
            Constr3DMakeHollow action = new Constr3DMakeHollow(box);
            Start(frame, action);
            action.WallThickness = 1.0;
            action.OnDone();

            Solid hollow = TheSolid(model);
            Assert.AreEqual(2, hollow.Shells.Length, "outer shell and cavity");
            Assert.AreEqual(1, hollow.Shells[0].GetConnectedFaceSets().Count);
            Assert.AreEqual(1000.0 - 512.0, hollow.Volume(1e-4), 1e-6 * 1000.0);
            Assert.IsTrue(project.Undo.UndoLastStep(), "one undo step");
            Assert.AreSame(box, TheSolid(model), "undo brings back the box");
            Assert.AreEqual(1000.0, TheSolid(model).Volume(1e-4), 1e-6 * 1000.0);
        }

        /// <summary>
        /// A solid that has been hollowed out without openings can be hollowed out again, e.g. to open it: the existing cavity
        /// is kept (subtracted from the new result). With the same wall thickness the result is the open box; the cavity of a
        /// thicker wall lies inside the new pocket, and the cavity of a thinner wall is opened by the pocket, which reaches into it.
        /// </summary>
        [TestMethod]
        [DataRow(1.0, 1.0, 1000.0 - 8.0 * 8.0 * 9.0, DisplayName = "same thickness")]
        [DataRow(2.0, 1.0, 1000.0 - 8.0 * 8.0 * 9.0, DisplayName = "the old cavity lies in the new pocket")]
        [DataRow(1.0, 2.0, 1000.0 - 512.0 - 6.0 * 6.0 * 1.0, DisplayName = "the new pocket reaches into the larger old cavity")]
        public void a_hollow_solid_can_be_opened_with_the_hollow_action(double first, double second, double expected)
        {
            (Project project, Model model, Solid box, IFrame frame) = Setup();
            Constr3DMakeHollow closed = new Constr3DMakeHollow(box);
            Start(frame, closed);
            closed.WallThickness = first;
            closed.OnDone();
            Solid hollow = TheSolid(model);
            Assert.AreEqual(2, hollow.Shells.Length);

            Constr3DMakeHollow open = new Constr3DMakeHollow();
            Start(frame, open);
            Click(open, "OnMouseOverSolid", "solidInput", hollow);
            Click(open, "OnMouseOverOpenFaces", "openFacesInput", TopFace(hollow));
            open.WallThickness = second;
            open.OnDone();

            Solid opened = TheSolid(model);
            Assert.AreEqual(expected, opened.Volume(1e-4), 1e-6 * 1000.0);
            Assert.AreEqual(0, opened.Shells[0].OpenEdgesExceptPoles.Length, "closed");
            Assert.AreEqual(1, opened.Shells.Length, "the pocket reaches into the old cavity, which is open now as well");
        }

        /// <summary>
        /// Solids hollowed out without openings by earlier builds of the action consist of a single shell with a part inside the
        /// hull. They can be opened as well, and their inner part counts as the cavity.
        /// </summary>
        [TestMethod]
        public void a_hollow_solid_of_a_single_shell_can_be_opened()
        {
            (Project project, Model model, Solid box, IFrame frame) = Setup();
            Shell[] hollowed = box.Shells[0].MakeHollow(new Face[0], 1.0);
            Assert.AreEqual(1, hollowed.Length);
            Assert.AreEqual(2, hollowed[0].GetConnectedFaceSets().Count, "a single shell with a part inside");
            model.Remove(box);
            Solid legacy = Solid.MakeSolid(hollowed[0]);
            model.Add(legacy);

            Constr3DMakeHollow open = new Constr3DMakeHollow();
            Start(frame, open);
            Click(open, "OnMouseOverSolid", "solidInput", legacy);
            Click(open, "OnMouseOverOpenFaces", "openFacesInput", TopFace(legacy));
            open.WallThickness = 1.0;
            open.OnDone();

            Assert.AreEqual(1000.0 - 8.0 * 8.0 * 9.0, TheSolid(model).Volume(1e-4), 1e-6 * 1000.0);
        }

        [TestMethod]
        public void an_impossible_value_leaves_the_solid_unchanged()
        {
            (Project project, Model model, Solid box, IFrame frame) = Setup();
            Shell original = box.Shells[0];
            Constr3DMakeHollow action = new Constr3DMakeHollow(box);
            Start(frame, action);
            action.WallThickness = 6.0; // more than half of the box: there is no cavity
            action.OnDone();

            Assert.AreSame(original, TheSolid(model).Shells[0]);
            Assert.AreEqual(1000.0, TheSolid(model).Volume(1e-4), 1e-6);
        }

        /// <summary>
        /// The context menu of a selection: with edges selected (in the mode "edges only" the selected objects are the 3d curves
        /// of the edges) fillet and chamfer are enabled and start their action with these edges, with faces selected push/pull
        /// and hollow out, with a solid selected hollow out.
        /// </summary>
        [TestMethod]
        public void the_context_menu_of_a_selection_starts_the_actions()
        {
            (Project project, Model model, Solid box, IFrame frame) = Setup();
            SelectObjectsAction select = new SelectObjectsAction(frame);
            Start(frame, select);
            FakeFrame fake = (FakeFrame)(object)frame;
            bool Enabled(string id)
            {
                CommandState state = new CommandState();
                Assert.IsTrue(select.OnUpdateCommand(id, state), id);
                return state.Enabled;
            }

            select.SetSelectedObjects(new GeoObjectList(BottomFrontEdge(box).Curve3D as IGeoObject));
            Assert.IsTrue(Enabled("MenuId.Constr.Solid.SelectedFillet"));
            Assert.IsTrue(Enabled("MenuId.Constr.Solid.SelectedChamfer"));
            Assert.IsFalse(Enabled("MenuId.Constr.Solid.SelectedPushPull"));
            Assert.IsFalse(Enabled("MenuId.Constr.Solid.SelectedMakeHollow"));
            Assert.IsTrue(select.OnCommand("MenuId.Constr.Solid.SelectedFillet"));
            Assert.IsInstanceOfType(fake.StartedAction, typeof(Constr3DFillet));
            Assert.AreEqual(0, select.GetSelectedObjects().Count, "the selection is cleared, the edges are replaced");

            select.SetSelectedObjects(new GeoObjectList(BottomFrontEdge(box).Curve3D as IGeoObject));
            Assert.IsTrue(select.OnCommand("MenuId.Constr.Solid.SelectedChamfer"));
            Assert.IsInstanceOfType(fake.StartedAction, typeof(Constr3DChamfer));

            select.SetSelectedObjects(new GeoObjectList(TopFace(box)));
            Assert.IsFalse(Enabled("MenuId.Constr.Solid.SelectedFillet"));
            Assert.IsTrue(Enabled("MenuId.Constr.Solid.SelectedPushPull"));
            Assert.IsTrue(Enabled("MenuId.Constr.Solid.SelectedMakeHollow"));
            Assert.IsTrue(select.OnCommand("MenuId.Constr.Solid.SelectedPushPull"));
            Assert.IsInstanceOfType(fake.StartedAction, typeof(Constr3DPushPull));

            select.SetSelectedObjects(new GeoObjectList(box));
            Assert.IsFalse(Enabled("MenuId.Constr.Solid.SelectedPushPull"));
            Assert.IsTrue(Enabled("MenuId.Constr.Solid.SelectedMakeHollow"));
            Assert.IsTrue(select.OnCommand("MenuId.Constr.Solid.SelectedMakeHollow"));
            Assert.IsInstanceOfType(fake.StartedAction, typeof(Constr3DMakeHollow));
        }

        /// <summary>
        /// The new commands are offered in the context menu of a selection (and in the "Edit" menu) and in the "Tools" menu,
        /// and have a text in every language.
        /// </summary>
        [TestMethod]
        public void the_commands_are_in_the_menus_and_have_texts()
        {
            string[] selected = { "MenuId.Constr.Solid.SelectedFillet", "MenuId.Constr.Solid.SelectedChamfer", "MenuId.Constr.Solid.SelectedPushPull", "MenuId.Constr.Solid.SelectedMakeHollow" };
            MenuWithHandler[] contextMenu = MenuResource.LoadMenuDefinition("MenuId.SelectedObjects", false, null);
            MenuWithHandler solidPopup = contextMenu.Single(m => m.ID == "MenuId.ConstrSelected.Solid");
            foreach (string id in selected) Assert.IsTrue(solidPopup.SubMenus.Any(m => m.ID == id), id);

            foreach (string id in selected.Concat(new[] { "MenuId.PushPull", "MenuId.MakeHollow", "Constr.PushPull", "Constr.PushPull.Faces",
                "Constr.PushPull.Distance", "Constr.MakeHollow", "Constr.MakeHollow.Solid", "Constr.MakeHollow.OpenFaces", "Constr.MakeHollow.Thickness" }))
            {
                Assert.IsTrue(StringTable.IsStringDefined(id), id);
            }
        }
    }
}
