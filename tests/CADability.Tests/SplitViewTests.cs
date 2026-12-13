using System.Drawing;
using System.Reflection;
using CADability.Actions;
using CADability.GeoObject;
using CADability.Substitutes;
using CADability.UserInterface;
// with UseWindowsForms (the Windows build of the tests), System.Windows.Forms has these types as well
using DragDropEffects = CADability.Substitutes.DragDropEffects;
using PaintEventArgs = CADability.Substitutes.PaintEventArgs;

namespace CADability.Tests
{
    /// <summary>
    /// The menu "View" → "Split window" (MenuId.Split.*): the frame splits the drawing area into several panes with the help of an
    /// <see cref="ISplitViewHost"/>, each pane showing its own view of the model. These tests use a frame with fake canvases and a
    /// fake host, as the Linux build has no window system.
    /// </summary>
    [TestClass]
    [DoNotParallelize] // the frame registers itself as FrameImpl.MainFrame
    public class SplitViewTests
    {
        /// <summary>
        /// A canvas without a window: it keeps the view it shows and connects it, like CadCanvas does.
        /// </summary>
        private class FakeCanvas : ICanvas
        {
            private IView view;
            public FakeCanvas(IFrame frame) { Frame = frame; }
            public int ShowViewCalls;
            public bool Disposed;
            public Rectangle ClientRectangle => new Rectangle(0, 0, 400, 300);
            public IFrame Frame { get; set; }
            public string Cursor { get; set; }
            public IPaintTo3D PaintTo3D => null;
            public event Action<ICanvas> OnPaintDone { add { } remove { } }
            public void Invalidate() { }
            public void ShowView(IView toShow)
            {
                ShowViewCalls++;
                view = toShow;
                view.Connect(this);
            }
            public IView GetView() => view;
            public System.Drawing.Point PointToClient(System.Drawing.Point mousePosition) => mousePosition;
            public void ShowContextMenu(MenuWithHandler[] contextMenu, System.Drawing.Point viewPosition, Action<int> collapsed = null) { }
            public DragDropEffects DoDragDrop(GeoObjectList dragList, DragDropEffects all) => DragDropEffects.None;
            public void ShowToolTip(string toDisplay) { }
        }

        /// <summary>
        /// Creates the canvases of the panes like the CADability.Forms host: the main canvas first, new canvases for the other panes,
        /// the canvases of the previous arrangement are dropped.
        /// </summary>
        private class FakeHost : ISplitViewHost
        {
            private readonly FakeCanvas main;
            private readonly List<FakeCanvas> additional = new List<FakeCanvas>();
            public bool Refuse; // simulates a host that cannot arrange the panes, e.g. because the canvas has no parent yet
            public int ArrangeCalls;
            public ICanvas Marked;
            public FakeHost(FakeCanvas main) { this.main = main; }
            public ICanvas[] ArrangePanes(SplitViewLayout layout)
            {
                if (Refuse) return null;
                ArrangeCalls++;
                foreach (FakeCanvas canvas in additional) canvas.Disposed = true;
                additional.Clear();
                int count = layout switch
                {
                    SplitViewLayout.Single => 1,
                    SplitViewLayout.DoubleHorizontal or SplitViewLayout.DoubleVertical => 2,
                    SplitViewLayout.TripleHorizontal or SplitViewLayout.TripleVertical => 3,
                    _ => 4
                };
                List<ICanvas> res = new List<ICanvas> { main };
                for (int i = 1; i < count; i++)
                {
                    FakeCanvas canvas = new FakeCanvas(main.Frame);
                    additional.Add(canvas);
                    res.Add(canvas);
                }
                Marked = null;
                return res.ToArray();
            }
            public void MarkActivePane(ICanvas canvas) { Marked = canvas; }
        }

        private class TestFrame : FrameImpl
        {
            private readonly IUIService uiService = DispatchProxy.Create<IUIService, ViewRotationTests.Fake>();
            public TestFrame(ICanvas canvas) : base(canvas) { }
            public override IUIService UIService => uiService;
        }

        private IFrame previousMainFrame;
        private TestFrame frame;
        private FakeCanvas main;
        private FakeHost host;

        [TestInitialize]
        public void CreateFrame()
        {
            previousMainFrame = FrameImpl.MainFrame;
            main = new FakeCanvas(null);
            frame = new TestFrame(main);
            main.Frame = frame;
            host = new FakeHost(main);
            frame.SplitViewHost = host;
            Project project = Project.CreateSimpleProject();
            project.GetActiveModel().Add(Make3D.MakeBox(new GeoPoint(0, 0, 0), 100 * GeoVector.XAxis, 50 * GeoVector.YAxis, 20 * GeoVector.ZAxis));
            frame.Project = project;
        }

        [TestCleanup]
        public void RestoreMainFrame()
        {
            // FrameImpl.Dispose would save the global settings, so only the static reference is restored
            FrameImpl.MainFrame = previousMainFrame;
        }

        private ModelView MainView => (ModelView)main.GetView();

        private ModelView PaneView(int index) => (ModelView)frame.PaneCanvases[index].GetView();

        private CommandState UpdateState(string menuId)
        {
            CommandState state = new CommandState();
            Assert.IsTrue(frame.OnUpdateCommand(menuId, state), menuId + " is handled by the frame");
            return state;
        }

        private static bool LooksIn(IView view, GeoVector direction) => Precision.SameNotOppositeDirection(view.Projection.Direction, direction);

        private static Delegate[] Handlers(ModelView view, string eventName)
        {
            Delegate d = (Delegate)typeof(ModelView).GetField(eventName, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(view);
            return d == null ? new Delegate[0] : d.GetInvocationList();
        }

        [TestMethod]
        public void WithoutSplittingTheFrameShowsOneView()
        {
            Assert.AreEqual(SplitViewLayout.Single, frame.SplitLayout);
            CollectionAssert.AreEqual(new ICanvas[] { main }, frame.PaneCanvases);
            Assert.AreSame(main.GetView(), frame.ActiveView);
            Assert.AreEqual(0, host.ArrangeCalls, "the host is not involved as long as the user does not split the drawing area");
            Assert.IsTrue(UpdateState("MenuId.Split.Single").Checked);
            Assert.IsTrue(UpdateState("MenuId.Split.Single").Enabled);
            Assert.IsFalse(UpdateState("MenuId.Split.Quadruple").Checked);
            Assert.IsTrue(UpdateState("MenuId.View.Split").Enabled);
            // choosing the current layout changes nothing
            Assert.IsTrue(frame.OnCommand("MenuId.Split.Single"));
            Assert.AreEqual(0, host.ArrangeCalls);
        }

        [TestMethod]
        public void WithoutHostTheSplitCommandsAreDisabled()
        {
            frame.SplitViewHost = null;
            Assert.IsFalse(UpdateState("MenuId.View.Split").Enabled);
            Assert.IsFalse(UpdateState("MenuId.Split.Quadruple").Enabled);
            Assert.IsFalse(frame.SetSplitLayout(SplitViewLayout.Quadruple));
            Assert.AreEqual(SplitViewLayout.Single, frame.SplitLayout);
        }

        [TestMethod]
        public void AHostThatCannotArrangeThePanesLeavesTheLayoutUnchanged()
        {
            host.Refuse = true;
            Assert.IsFalse(frame.SetSplitLayout(SplitViewLayout.DoubleVertical));
            Assert.AreEqual(SplitViewLayout.Single, frame.SplitLayout);
            Assert.AreEqual(1, frame.PaneCanvases.Length);
        }

        [TestMethod]
        public void QuadrupleShowsTopIsometricFrontAndRight()
        {
            ModelView mainView = MainView;
            Assert.IsTrue(LooksIn(mainView, -GeoVector.ZAxis), "a new project shows the model from the top");
            int modelViews = frame.Project.ModelViewCount;
            IView[] viewsBefore = frame.AllViews;

            Assert.IsTrue(frame.OnCommand("MenuId.Split.Quadruple"));

            Assert.AreEqual(SplitViewLayout.Quadruple, frame.SplitLayout);
            ICanvas[] panes = frame.PaneCanvases;
            Assert.AreEqual(4, panes.Length);
            Assert.AreSame(main, panes[0], "the main canvas is the first pane");
            Assert.AreSame(mainView, main.GetView(), "the main pane keeps its view");
            Assert.AreEqual(1, main.ShowViewCalls, "the view of the main pane is not shown again");
            // the existing view takes the place of the top view in the classic arrangement top | isometric over front | right
            Assert.IsTrue(LooksIn(PaneView(1), new GeoVector(-1, -1, -1)), "top right: isometric");
            Assert.IsTrue(LooksIn(PaneView(2), GeoVector.YAxis), "bottom left: front");
            Assert.IsTrue(LooksIn(PaneView(3), -GeoVector.XAxis), "bottom right: right");
            for (int i = 1; i < 4; i++)
            {
                Assert.AreSame(mainView.Model, PaneView(i).Model, "all panes show the same model");
                Assert.AreSame(panes[i], ((IView)PaneView(i)).Canvas);
                CollectionAssert.Contains(frame.AllViews, PaneView(i), "the actions reach the panes through AllViews");
            }
            Assert.AreEqual(viewsBefore.Length + 3, frame.AllViews.Length);
            Assert.AreEqual(modelViews, frame.Project.ModelViewCount, "the views of the panes are not added to the project");
            Assert.AreSame(mainView, frame.ActiveView);
            Assert.AreSame(main, host.Marked, "the main pane is the active pane");
            Assert.IsTrue(UpdateState("MenuId.Split.Quadruple").Checked);
            Assert.IsFalse(UpdateState("MenuId.Split.Single").Checked);
        }

        [TestMethod]
        public void TwoAndThreePanesAddFrontAndSideViews()
        {
            Assert.IsTrue(frame.SetSplitLayout(SplitViewLayout.DoubleHorizontal));
            Assert.AreEqual(2, frame.PaneCanvases.Length);
            Assert.IsTrue(LooksIn(PaneView(1), GeoVector.YAxis), "the second pane shows the front");
            Assert.IsTrue(UpdateState("MenuId.Split.DoubleHor").Checked);

            Assert.IsTrue(frame.SetSplitLayout(SplitViewLayout.TripleVertical));
            Assert.AreEqual(3, frame.PaneCanvases.Length);
            Assert.IsTrue(LooksIn(PaneView(1), GeoVector.YAxis), "front");
            Assert.IsTrue(LooksIn(PaneView(2), -GeoVector.XAxis), "right");
            Assert.IsTrue(UpdateState("MenuId.Split.TripleVer").Checked);
            Assert.IsFalse(UpdateState("MenuId.Split.DoubleHor").Checked);
        }

        [TestMethod]
        public void TheFrontPaneDrawsOnTheFrontPlane()
        {
            frame.SetSplitLayout(SplitViewLayout.DoubleVertical);
            // like the menu command "front": the drawing plane xy would be seen edge on and is replaced
            Assert.IsTrue(Precision.SameNotOppositeDirection(PaneView(1).Projection.DrawingPlane.Normal, GeoVector.YAxis)
                || Precision.SameNotOppositeDirection(PaneView(1).Projection.DrawingPlane.Normal, -GeoVector.YAxis));
            Assert.IsTrue(Precision.SameNotOppositeDirection(MainView.Projection.DrawingPlane.Normal, GeoVector.ZAxis), "the main view is unchanged");
        }

        [TestMethod]
        public void ClickingAPaneMakesItTheActiveViewForTheCommands()
        {
            frame.SetSplitLayout(SplitViewLayout.Quadruple);
            ModelView mainView = MainView;
            ModelView front = PaneView(2);
            Assert.IsFalse(UpdateState("MenuId.Projection.Direction.FromFront").Checked);

            frame.ActiveView = front; // what ModelView.OnMouseDown does

            Assert.AreSame(front, frame.ActiveView);
            Assert.AreSame(frame.PaneCanvases[2], host.Marked, "the clicked pane is marked");
            Assert.AreSame(mainView, main.GetView(), "the view does not move to the main canvas");
            Assert.AreSame(front, frame.PaneCanvases[2].GetView());
            Assert.AreEqual(1, main.ShowViewCalls);
            Assert.IsTrue(UpdateState("MenuId.Projection.Direction.FromFront").Checked, "the update handler looks at the active pane");
            Assert.IsFalse(UpdateState("MenuId.Projection.Direction.FromTop").Checked);

            double frontScale = front.Projection.WorldToDeviceFactor;
            double mainScale = mainView.Projection.WorldToDeviceFactor;
            frame.OnCommand("MenuId.Zoom.DetailPlus");
            Assert.AreNotEqual(frontScale, front.Projection.WorldToDeviceFactor, 1e-9, "the zoom command acts on the active pane");
            Assert.AreEqual(mainScale, mainView.Projection.WorldToDeviceFactor, 1e-9, "the other panes keep their zoom");

            frame.ActiveView = mainView;
            Assert.AreSame(main, host.Marked);
            Assert.IsTrue(UpdateState("MenuId.Projection.Direction.FromTop").Checked);
        }

        [TestMethod]
        public void TheViewUnderTheMouseIsActiveButTheClickedPaneStaysMarked()
        {
            frame.SetSplitLayout(SplitViewLayout.Quadruple);
            ModelView mainView = MainView;
            IView iso = PaneView(1), front = PaneView(2);

            iso.OnMouseEnter(EventArgs.Empty);
            Assert.AreSame(iso, frame.ActiveView, "the actions process the mouse input in the active view");
            Assert.AreSame(main, host.Marked, "moving the mouse over a pane does not make it the active pane");
            iso.OnMouseLeave(EventArgs.Empty);
            Assert.AreSame(mainView, frame.ActiveView, "a command from the menu acts on the pane that was clicked last");

            // the mouse moves from one pane into the other, the window system may report the leave after the enter
            iso.OnMouseEnter(EventArgs.Empty);
            front.OnMouseEnter(EventArgs.Empty);
            iso.OnMouseLeave(EventArgs.Empty);
            Assert.AreSame(front, frame.ActiveView);
            front.OnMouseLeave(EventArgs.Empty);
            Assert.AreSame(mainView, frame.ActiveView);
        }

        [TestMethod]
        public void TheActionHandlersAreCopiedToThePanes()
        {
            // the select action, which runs after a project has been opened, paints the selection in all views
            Assert.IsTrue(Handlers(MainView, "PaintSelectEvent").Any(d => d.Target is SelectObjectsAction));
            // a handler of something else that paints in one view only, e.g. a context menu
            PaintView onlyInMain = (Rectangle extent, IView view, IPaintTo3D paintTo3D) => { };
            ((IView)MainView).SetPaintHandler(PaintBuffer.DrawingAspect.Select, onlyInMain);

            frame.SetSplitLayout(SplitViewLayout.TripleHorizontal);

            for (int i = 1; i < 3; i++)
            {
                Delegate[] handlers = Handlers(PaneView(i), "PaintSelectEvent");
                Assert.AreEqual(1, handlers.Count(d => d.Target is SelectObjectsAction), "the selection shows in every pane");
                CollectionAssert.DoesNotContain(handlers, onlyInMain);
            }
        }

        [TestMethod]
        public void SingleRestoresOneViewAndReleasesThePanes()
        {
            ModelView mainView = MainView;
            int viewCount = frame.AllViews.Length;
            frame.SetSplitLayout(SplitViewLayout.Quadruple);
            ModelView front = PaneView(2);
            frame.ActiveView = front;

            Assert.IsTrue(frame.OnCommand("MenuId.Split.Single"));

            Assert.AreEqual(SplitViewLayout.Single, frame.SplitLayout);
            CollectionAssert.AreEqual(new ICanvas[] { main }, frame.PaneCanvases);
            Assert.AreSame(mainView, main.GetView());
            Assert.AreSame(mainView, frame.ActiveView, "the main view is the active view again");
            Assert.AreEqual(viewCount, frame.AllViews.Length);
            CollectionAssert.DoesNotContain(frame.AllViews, front);
            Assert.AreEqual(0, Handlers(front, "PaintSelectEvent").Length, "the released view no longer refers to the actions");
            bool eventsConnected = (bool)typeof(ProjectedModel).GetField("eventsConnected", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(front.ProjectedModel);
            Assert.IsFalse(eventsConnected, "the released view no longer follows the model");
            Assert.IsTrue(UpdateState("MenuId.Split.Single").Checked);

            // with a single pane, setting the active view shows it on the canvas as before
            frame.ActiveView = mainView;
            Assert.AreEqual(1, main.ShowViewCalls);
        }

        [TestMethod]
        public void OpeningAnotherProjectKeepsTheLayout()
        {
            frame.SetSplitLayout(SplitViewLayout.DoubleVertical);
            ModelView oldPane = PaneView(1);
            ICanvas paneCanvas = frame.PaneCanvases[1];

            Project other = Project.CreateSimpleProject();
            frame.Project = other;

            Assert.AreEqual(SplitViewLayout.DoubleVertical, frame.SplitLayout);
            Assert.AreSame(paneCanvas, frame.PaneCanvases[1], "the panes stay");
            Assert.AreNotSame(oldPane, PaneView(1));
            Assert.AreSame(other.GetActiveModel(), PaneView(1).Model, "the pane shows the new project");
            Assert.AreSame(other.GetActiveModel(), MainView.Model);
            CollectionAssert.DoesNotContain(frame.AllViews, oldPane);
            Assert.AreSame(MainView, frame.ActiveView);
            Assert.AreSame(main, host.Marked);
        }

        [TestMethod]
        public void TheViewsOfThePanesRepaintWhenTheModelChanges()
        {
            frame.SetSplitLayout(SplitViewLayout.DoubleVertical);
            ModelView pane = PaneView(1);
            ((IView)pane).OnPaint(new PaintEventArgs()); // without a paint interface, the paint does nothing
            int repaints = 0;
            pane.ProjectedModel.NeedsRepaintEvent += (sender, args) => repaints++;
            frame.Project.GetActiveModel().Add(Line.TwoPoints(GeoPoint.Origin, new GeoPoint(10, 10, 10)));
            Assert.IsTrue(repaints > 0);
        }
    }
}
