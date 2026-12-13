using CADability.GeoObject;
using System.Collections.Generic;
using System.Linq;

namespace CADability.Actions
{
    /// <summary>
    /// Construction action that hollows out a solid ("shell" command of other CAD systems): the user picks the solid, the
    /// faces to be removed (the openings, optional) and the wall thickness. The original faces stay the outer skin, the
    /// wall is built inwards, see <see cref="ShellExtensions.MakeHollow"/>. Without openings the result is a closed solid
    /// with an enclosed cavity. The inner walls are shown as a preview while the input changes, and when the action is done
    /// the solid is replaced by the result in one undo step. Menu id: "MenuId.MakeHollow", from a selection of faces or a
    /// solid "MenuId.Constr.Solid.SelectedMakeHollow"; action id "Constr.MakeHollow".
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
        private Shell[] results; // the hollow shells, null when there is no valid result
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

            base.SetInput(solidInput, openFacesInput, thicknessInput);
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
                Recalc();
            }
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
        private static Shell[] HollowOut(Shell copy, List<Face> copiedFaces, List<Shell> cavities, double thickness)
        {
            (Shell hull, List<Shell> inner) = ModifyShellHelper.SplitHull(copy);
            List<Shell> allCavities = new List<Shell>(cavities);
            allCavities.AddRange(inner);
            Shell[] result = hull.MakeHollow(copiedFaces, thickness);
            foreach (Shell cavity in allCavities)
            {
                BoundingCube cavityExtent = cavity.GetExtent(0.0);
                List<Shell> next = new List<Shell>();
                foreach (Shell part in result)
                {
                    if (BoundingCube.Disjoint(part.GetExtent(0.0), cavityExtent))
                    {
                        next.Add(part);
                        continue;
                    }
                    BooleanOperation bo = new BooleanOperation();
                    bo.SetShells(part, cavity.Clone() as Shell, BooleanOperation.Operation.difference);
                    Shell[] parts = bo.Execute();
                    if (parts == null || parts.Length == 0) return null; // nothing would be left
                    next.AddRange(parts);
                }
                result = next.ToArray();
            }
            return result;
        }
        /// <summary>
        /// Hollows out a copy of the shell with <see cref="ShellExtensions.MakeHollow"/> and shows the inner walls as a
        /// preview. Returns false when the shell cannot be hollowed out with the current thickness.
        /// </summary>
        private bool Recalc()
        {
            results = null;
            bool ok = true;
            if (shell != null && thickness > 0.0)
            {
                List<Shell> cavities = ModifyShellHelper.CavitiesOfSolid(shell);
                Shell[] hollow = ModifyShellHelper.OnCopy(shell, openFaces, (copy, copiedFaces) => HollowOut(copy, copiedFaces, cavities, thickness));
                if (hollow != null && hollow.Length > 0 && hollow.All(s => s.OpenEdgesExceptPoles.Length == 0)) results = hollow;
                ok = results != null;
            }
            if (actionIsSet)
            {
                if (results != null) preview.Show(FeedBack, ModifyShellHelper.NewFaces(shell, results));
                else preview.Clear();
            }
            return ok;
        }
        /// <inheritdoc/>
        public override void OnDone()
        {
            if (results == null) Recalc(); // e.g. when the values were set by code and no input changed
            preview.Clear();
            if (results != null) ModifyShellHelper.Replace(Frame.Project, shell, results, true);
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
