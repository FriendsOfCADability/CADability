using CADability.GeoObject;
using CADability.UserInterface;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace CADability.Actions
{
    /// <summary>
    /// Construction action that hollows out a solid ("shell" command of other CAD systems): the user picks the solid, the
    /// faces to be removed (the openings, optional) and the wall thickness. The original faces stay the outer skin, the
    /// wall is built inwards, see <see cref="ShellExtensions.MakeHollow(Shell, IEnumerable{Face}, double)"/>. Without openings the result is a closed solid
    /// with an enclosed cavity. The inner walls are shown as a preview while the input changes, and when the action is done
    /// the solid is replaced by the result in one undo step. Menu id: "MenuId.MakeHollow", from a selection of faces or a
    /// solid "MenuId.Constr.Solid.SelectedMakeHollow"; action id "Constr.MakeHollow".
    /// <para>The solid is hollowed out in a background task (see <see cref="ConstructAction.StartBackgroundTask"/>), once for
    /// each state of the input, so the user interface stays responsive; the preview follows when the task is done, and
    /// finishing the action waits for it. When there is no result, a line below the inputs says why (the wall is too thick,
    /// everything is open, ...), and so does a message box when the action is finished without a result.</para>
    /// </summary>
    public class Constr3DMakeHollow : ConstructAction
    {
        private static readonly DefaultLength defaultThickness = new DefaultLength(DefaultLength.StartValue.ViewWidth40); // keeps the last used thickness
        private GeoObjectInput solidInput;
        private GeoObjectInput openFacesInput;
        private LengthInput thicknessInput;
        private Shell shell; // the shell to hollow out
        private readonly List<Face> openFaces;
        private double thickness;
        private MessageInput messageInput; // tells why there is no result
        private Shell[] results; // the hollow shells, null when there is no valid result (or none yet)
        private MakeHollowFailure failure; // why there is no result
        private volatile Computation current; // the computation for the current input, null when the input is incomplete
        private readonly object computeLock = new object(); // one computation at a time: a superseded one cannot be stopped
        private int computations; // how often a solid has been hollowed out, for tests
        private readonly ModifyShellHelper.Preview preview = new ModifyShellHelper.Preview();
        private bool actionIsSet; // OnSetAction was called, the feedback can be used

        /// <summary>
        /// Creates the action with nothing preselected; the user picks the solid and the openings in the view.
        /// </summary>
        public Constr3DMakeHollow()
        {
            openFaces = new List<Face>();
        }
        /// <summary>
        /// Creates the action for the given solid without openings, e.g. from the context menu of a selected solid. The
        /// user can still pick faces as openings.
        /// </summary>
        /// <param name="solid">the solid to hollow out</param>
        public Constr3DMakeHollow(Solid solid) : this()
        {
            if (solid != null && solid.Shells.Length > 0) shell = solid.Shells[0]; // cavities are kept, see Recalc
        }
        /// <summary>
        /// Creates the action with the given faces as openings, e.g. from the context menu of selected faces. Only faces of
        /// the shell of the first face are used.
        /// </summary>
        /// <param name="openFaces">the faces to remove</param>
        public Constr3DMakeHollow(IEnumerable<Face> openFaces) : this()
        {
            foreach (Face face in openFaces)
            {
                if (!(face.Owner is Shell sh)) continue;
                if (shell == null) shell = sh;
                if (sh == shell && !this.openFaces.Contains(face)) this.openFaces.Add(face);
            }
        }
        /// <summary>
        /// The wall thickness, measured inwards from the faces of the solid. Set it before the action is started to provide
        /// the value; the user can still change it.
        /// </summary>
        public double WallThickness
        {
            get { return thickness; }
            set
            {
                if (actionIsSet) thicknessInput.ForceValue(value);
                else OnSetThickness(value);
            }
        }
        /// <inheritdoc/>
        public override string GetID()
        {
            return "Constr.MakeHollow";
        }
        /// <inheritdoc/>
        public override void OnSetAction()
        {
            base.TitleId = "Constr.MakeHollow";

            solidInput = new GeoObjectInput("Constr.MakeHollow.Solid");
            solidInput.MultipleInput = false;
            solidInput.MouseOverGeoObjectsEvent += new GeoObjectInput.MouseOverGeoObjectsDelegate(OnMouseOverSolid);

            openFacesInput = new GeoObjectInput("Constr.MakeHollow.OpenFaces");
            openFacesInput.FacesOnly = true;
            openFacesInput.MultipleInput = true;
            openFacesInput.Optional = true; // without openings the result is a closed solid with a cavity
            openFacesInput.MouseOverGeoObjectsEvent += new GeoObjectInput.MouseOverGeoObjectsDelegate(OnMouseOverOpenFaces);

            thicknessInput = new LengthInput("Constr.MakeHollow.Thickness");
            thicknessInput.SetLengthEvent += new LengthInput.SetLengthDelegate(OnSetThickness);
            thicknessInput.GetLengthEvent += new LengthInput.GetLengthDelegate(() => thickness);
            if (thickness <= 0.0) thicknessInput.DefaultLength = defaultThickness; // a thickness set by code is kept
            thicknessInput.ForwardMouseInputTo = new object[] { solidInput, openFacesInput };

            messageInput = new MessageInput();

            base.SetInput(solidInput, openFacesInput, thicknessInput, messageInput);
            base.OnSetAction();
            actionIsSet = true;
            if (shell != null)
            {
                ShowShell();
                solidInput.Fixed = true;
                if (openFaces.Count > 0)
                {
                    openFacesInput.SetGeoObject(openFaces.ToArray(), null);
                    foreach (Face face in openFaces) FeedBack.AddSelected(face);
                    openFacesInput.Fixed = true;
                    SetFocus(thicknessInput, false);
                }
                else SetFocus(openFacesInput, false);
            }
            Recalc(); // the only computation at the start: the values set so far (the default thickness) did not compute
        }
        /// <summary>
        /// Why the current input has no result; <see cref="MakeHollowFailure.None"/> when there is a result, when the
        /// input is incomplete or while the result is still being computed (see <see cref="WaitForResult"/>).
        /// </summary>
        internal MakeHollowFailure Failure
        {
            get { return failure; }
        }
        /// <summary>
        /// The resource id of the message that tells the user why there is no result, null when nothing is shown.
        /// </summary>
        internal string MessageId
        {
            get { return messageInput?.MessageId; }
        }
        /// <summary>
        /// How often the action has hollowed out a solid: once for each state of the input.
        /// </summary>
        internal int Computations
        {
            get { return Volatile.Read(ref computations); }
        }
        /// <summary>
        /// Waits until the solid is hollowed out for the current input and the preview and the message are up to date.
        /// Must be called from the thread the action runs on.
        /// </summary>
        internal void WaitForResult()
        {
            WaitForBackgroundTask();
        }
        /// <summary>
        /// The resource id of the text for <paramref name="failure"/>: its label is the short message, its info text the
        /// explanation.
        /// </summary>
        internal static string MessageIdOf(MakeHollowFailure failure)
        {
            return failure == MakeHollowFailure.None ? null : "Constr.MakeHollow.Error." + failure.ToString();
        }
        private IGeoObject ShellOrSolid(Shell sh)
        {
            if (sh.Owner is Solid sld) return sld;
            return sh;
        }
        private void ShowShell()
        {
            IGeoObject go = ShellOrSolid(shell);
            solidInput.SetGeoObject(new IGeoObject[] { go }, go);
        }
        private bool OnSetThickness(double length)
        {
            if (length <= 0.0) return false;
            thickness = length;
            return Recalc();
        }
        private bool OnMouseOverSolid(GeoObjectInput sender, IGeoObject[] geoObjects, bool up)
        {
            Shell found = null;
            foreach (IGeoObject go in geoObjects)
            {
                if (go is Solid sld && sld.Shells.Length > 0) found = sld.Shells[0]; // the outer shell, cavities are kept
                else if (go is Shell sh && sh.OpenEdgesExceptPoles.Length == 0) found = sh;
                if (found != null) break;
            }
            if (found == null) return false;
            if (up) SetShell(found);
            return true;
        }
        private void SetShell(Shell sh)
        {
            if (sh == shell) return;
            foreach (Face f in openFaces) FeedBack.RemoveSelected(f);
            openFaces.Clear();
            openFacesInput.SetGeoObject(new IGeoObject[0], null);
            shell = sh;
            ShowShell();
            Recalc();
        }
        private bool OnMouseOverOpenFaces(GeoObjectInput sender, IGeoObject[] geoObjects, bool up)
        {
            Face face = geoObjects.OfType<Face>().FirstOrDefault(f => f.Owner is Shell sh && (shell == null || sh == shell));
            if (face == null) face = geoObjects.OfType<Face>().FirstOrDefault(f => f.Owner is Shell sh && (!(sh.Owner is Solid sld) || sld.Shells[0] == sh));
            if (face == null) return false;
            if (up)
            {
                if (face.Owner != shell)
                {   // a face of another solid selects this solid
                    SetShell(face.Owner as Shell);
                    solidInput.Fixed = true;
                }
                if (openFaces.Remove(face)) FeedBack.RemoveSelected(face); // clicking an opening again closes it
                else
                {
                    openFaces.Add(face);
                    FeedBack.AddSelected(face);
                }
                openFacesInput.SetGeoObject(openFaces.ToArray(), null);
                Recalc();
            }
            return true;
        }
        /// <summary>
        /// Hollows out <paramref name="copy"/> and keeps the cavities the solid already has: the hollow action applied to a
        /// solid that has been hollowed out before, e.g. to open it now, must not lose the existing cavity or fail on it. The
        /// cavities are the other shells of the solid (<paramref name="cavities"/>) or, for a solid hollowed out without openings
        /// by earlier builds, the parts inside the hull of the shell itself. They are subtracted from the result; where an
        /// existing cavity lies in the new pocket, this changes nothing.
        /// </summary>
        private static Shell[] HollowOut(Shell copy, List<Face> copiedFaces, List<Shell> cavities, double thickness, out MakeHollowFailure failure)
        {
            (Shell hull, List<Shell> inner) = ModifyShellHelper.SplitHull(copy);
            List<Shell> allCavities = new List<Shell>(cavities);
            allCavities.AddRange(inner);
            Shell[] result = hull.MakeHollow(copiedFaces, thickness, out failure);
            foreach (Shell cavity in allCavities)
            {
                BoundingBox cavityExtent = cavity.GetExtent(0.0);
                List<Shell> next = new List<Shell>();
                foreach (Shell part in result)
                {
                    if (BoundingBox.Disjoint(part.GetExtent(0.0), cavityExtent))
                    {
                        next.Add(part);
                        continue;
                    }
                    BooleanOperation bo = new BooleanOperation();
                    bo.SetShells(part, cavity.Clone() as Shell, BooleanOperation.Operation.difference);
                    Shell[] parts = bo.Execute();
                    if (parts == null || parts.Length == 0)
                    {   // nothing would be left
                        failure = MakeHollowFailure.Failed;
                        return null;
                    }
                    next.AddRange(parts);
                }
                result = next.ToArray();
            }
            return result;
        }
        /// <summary>
        /// One computation of the hollow solid: the input it is made for, a copy of the shell and of its cavities (made on
        /// the thread of the action, so that the background task does not touch the model), and the result.
        /// </summary>
        private sealed class Computation
        {
            private readonly Shell shell;
            private readonly Face[] openFaces;
            private readonly double thickness;
            private readonly Shell copy;
            private readonly List<Face> copiedFaces = new List<Face>();
            private readonly List<Shell> cavities;
            public Shell[] Results; // null when there is no result
            public MakeHollowFailure Failure;
            public Computation(Shell shell, List<Face> openFaces, double thickness)
            {
                this.shell = shell;
                this.openFaces = openFaces.ToArray();
                this.thickness = thickness;
                cavities = ModifyShellHelper.CavitiesOfSolid(shell);
                Dictionary<Face, Face> clonedFaces = new Dictionary<Face, Face>();
                copy = shell.Clone(null, null, clonedFaces);
                foreach (Face face in openFaces)
                {
                    if (clonedFaces.TryGetValue(face, out Face clone)) copiedFaces.Add(clone);
                }
            }
            /// <summary>
            /// True when this computation is the one for the given input.
            /// </summary>
            public bool IsFor(Shell shell, List<Face> openFaces, double thickness)
            {
                return shell == this.shell && thickness == this.thickness && openFaces.Count == this.openFaces.Length && this.openFaces.All(openFaces.Contains);
            }
            public void Run()
            {
                try
                {
                    Shell[] hollow = HollowOut(copy, copiedFaces, cavities, thickness, out Failure);
                    if (Failure != MakeHollowFailure.None) return;
                    if (hollow == null || hollow.Length == 0) Failure = MakeHollowFailure.Failed;
                    else if (hollow.Any(s => s.OpenEdgesExceptPoles.Length > 0)) Failure = MakeHollowFailure.NotClosed;
                    else Results = hollow;
                }
                catch (Exception e) when (!(e is ThreadAbortException))
                {   // the kernel may throw on unusual geometry; for the user this is just "not possible"
                    Results = null;
                    Failure = MakeHollowFailure.Failed;
                }
            }
        }
        /// <summary>
        /// Hollows out a copy of the shell with <see cref="ShellExtensions.MakeHollow(Shell, IEnumerable{Face}, double)"/> for the current input, unless that
        /// has been done or started already, and shows the inner walls as a preview, or the reason why there is no result.
        /// With a <see cref="SynchronizationContext"/> (a user interface) the computation runs in a background task and the
        /// preview follows when it is done; without one there is no way back to this thread, and it is computed here.
        /// Returns false when it is known that the shell cannot be hollowed out with the current input.
        /// </summary>
        private bool Recalc()
        {
            if (!actionIsSet) return true; // values set before the action starts are computed when it starts
            if (shell == null || thickness <= 0.0)
            {   // incomplete input: nothing to compute and nothing to complain about
                CancelBackgroundTask();
                current = null;
                ShowResult(null, MakeHollowFailure.None);
                return true;
            }
            if (current != null && current.IsFor(shell, openFaces, thickness)) return IsBackgroundTaskActive || results != null;
            Computation computation = new Computation(shell, openFaces, thickness);
            current = computation;
            results = null; // the preview and the message stay as they are until the new result is there
            if (SynchronizationContext.Current == null)
            {
                CancelBackgroundTask();
                Compute(computation);
                Computed(computation);
                return results != null;
            }
            StartBackgroundTask(new Func<Computation, Computation>(Compute), new Action<Computation>(Computed), computation);
            return true;
        }
        /// <summary>
        /// Runs the computation, in the background task. A computation that has been superseded while it was waiting for
        /// the one before is skipped.
        /// </summary>
        private Computation Compute(Computation computation)
        {
            lock (computeLock)
            {
                if (computation != current) return computation;
                Interlocked.Increment(ref computations);
                computation.Run();
            }
            return computation;
        }
        /// <summary>
        /// Takes the result of the computation, on the thread of the action.
        /// </summary>
        private void Computed(Computation computation)
        {
            if (computation != current) return; // the input has changed in the meantime
            ShowResult(computation.Results, computation.Failure);
        }
        private void ShowResult(Shell[] hollow, MakeHollowFailure why)
        {
            results = hollow;
            failure = why;
            if (results != null) preview.Show(FeedBack, ModifyShellHelper.NewFaces(shell, results));
            else preview.Clear();
            messageInput.SetMessage(MessageIdOf(failure));
        }
        /// <inheritdoc/>
        public override void OnDone()
        {
            Recalc(); // e.g. when the values were set by code and no input changed; does nothing when it is computed already
            WaitForBackgroundTask();
            preview.Clear();
            if (results != null) ModifyShellHelper.Replace(Frame.Project, shell, results, true);
            else if (failure != MakeHollowFailure.None)
            {   // the action ends without having changed anything: say why
                string id = MessageIdOf(failure);
                string text = StringTable.GetString(id, StringTable.Category.label);
                string explanation = StringTable.GetString(id, StringTable.Category.info);
                if (!string.IsNullOrEmpty(explanation)) text += Environment.NewLine + explanation;
                Frame.UIService?.ShowMessageBox(text, StringTable.GetString("Constr.MakeHollow", StringTable.Category.label), Substitutes.MessageBoxButtons.OK);
            }
            // a thickness that gave no result is not the default of the next use of the action
            if (results == null) thicknessInput.DefaultLength = null;
            base.OnDone();
        }
        /// <inheritdoc/>
        public override void OnRemoveAction()
        {
            preview.Clear();
            base.OnRemoveAction();
        }
    }
}
