using CADability.GeoObject;
using System.Collections.Generic;
using System.Linq;

namespace CADability.Actions
{
    /// <summary>
    /// Construction action that moves faces of a solid or shell along their normals ("push/pull"): the user picks one or
    /// more faces of a shell and enters the distance. A positive distance pulls the faces outwards (the solid grows), a
    /// negative one pushes them inwards. The adjacent faces are extended or shortened in their own surfaces, see
    /// <see cref="ShellExtensions.PushPull"/>. The moved faces are shown as a preview while the input changes, and when the
    /// action is done the shell is replaced by the result in one undo step. Menu id: "MenuId.PushPull", from a selection of
    /// faces "MenuId.Constr.Solid.SelectedPushPull"; action id "Constr.PushPull".
    /// </summary>
    public class Constr3DPushPull : ConstructAction
    {
        private static readonly DefaultLength defaultDistance = new DefaultLength(DefaultLength.StartValue.ViewWidth40); // keeps the last used distance
        private GeoObjectInput facesInput;
        private LengthInput distanceInput;
        private readonly List<Face> faces;
        private Shell shell; // the shell of the faces
        private double distance;
        private Shell result; // the modified copy of the shell, null when there is no valid result
        private readonly ModifyShellHelper.Preview preview = new ModifyShellHelper.Preview();
        private bool actionIsSet; // OnSetAction was called, the feedback can be used

        /// <summary>
        /// Creates the action with no faces preselected; the user picks them in the view.
        /// </summary>
        public Constr3DPushPull()
        {
            faces = new List<Face>();
        }
        /// <summary>
        /// Creates the action with the given faces already selected, e.g. from the context menu of a selection. Only faces of
        /// the shell of the first face are used. The face input is then fixed and the focus starts at the distance input.
        /// </summary>
        /// <param name="preselected">the faces to move</param>
        public Constr3DPushPull(IEnumerable<Face> preselected)
        {
            faces = new List<Face>();
            foreach (Face face in preselected)
            {
                if (!(face.Owner is Shell sh)) continue;
                if (shell == null) shell = sh;
                if (sh == shell && !faces.Contains(face)) faces.Add(face);
            }
        }
        /// <summary>
        /// The distance by which the faces are moved along their normals: positive moves them outwards, negative inwards.
        /// Set it before the action is started to provide the value; the user can still change it.
        /// </summary>
        public double Distance
        {
            get { return distance; }
            set
            {
                if (actionIsSet) distanceInput.ForceValue(value);
                else OnSetDistance(value);
            }
        }
        /// <inheritdoc/>
        public override string GetID()
        {
            return "Constr.PushPull";
        }
        /// <inheritdoc/>
        public override void OnSetAction()
        {
            base.TitleId = "Constr.PushPull";

            facesInput = new GeoObjectInput("Constr.PushPull.Faces");
            facesInput.FacesOnly = true;
            facesInput.MultipleInput = true;
            facesInput.MouseOverGeoObjectsEvent += new GeoObjectInput.MouseOverGeoObjectsDelegate(OnMouseOverFaces);

            distanceInput = new LengthInput("Constr.PushPull.Distance");
            distanceInput.SetLengthEvent += new LengthInput.SetLengthDelegate(OnSetDistance);
            distanceInput.GetLengthEvent += new LengthInput.GetLengthDelegate(() => distance);
            if (distance == 0.0) distanceInput.DefaultLength = defaultDistance; // a distance set by code is kept
            distanceInput.ForwardMouseInputTo = facesInput;

            base.SetInput(facesInput, distanceInput);
            base.OnSetAction();
            actionIsSet = true;
            if (faces.Count > 0)
            {
                facesInput.SetGeoObject(faces.ToArray(), null);
                foreach (Face face in faces) FeedBack.AddSelected(face);
                facesInput.Fixed = true;
                SetFocus(distanceInput, false);
                Recalc();
            }
        }
        private bool OnSetDistance(double length)
        {
            if (length == 0.0) return false; // nothing to move
            distance = length;
            return Recalc();
        }
        private bool OnMouseOverFaces(GeoObjectInput sender, IGeoObject[] geoObjects, bool up)
        {
            Face face = geoObjects.OfType<Face>().FirstOrDefault(f => f.Owner is Shell);
            if (face == null) return false;
            if (up)
            {
                if (face.Owner != shell)
                {   // a face of another shell starts a new selection
                    foreach (Face f in faces) FeedBack.RemoveSelected(f);
                    faces.Clear();
                    shell = face.Owner as Shell;
                }
                if (faces.Remove(face)) FeedBack.RemoveSelected(face); // clicking a selected face deselects it
                else
                {
                    faces.Add(face);
                    FeedBack.AddSelected(face);
                }
                facesInput.SetGeoObject(faces.ToArray(), null);
                // The input takes several faces, so a click does not fix it. Once a face is selected it is optional: otherwise
                // Enter in the distance field returned to the face input and the action was never finished (as Constr3DFillet does).
                facesInput.Optional = faces.Count > 0;
                Recalc();
            }
            return true;
        }
        /// <summary>
        /// Moves the faces on a copy of the shell with <see cref="ShellExtensions.PushPull"/> and shows the moved faces as
        /// a preview. Returns false when the faces cannot be moved by the current distance.
        /// </summary>
        private bool Recalc()
        {
            result = null;
            bool ok = true;
            if (shell != null && faces.Count > 0 && distance != 0.0)
            {
                result = ModifyShellHelper.OnCopy(shell, faces, (copy, copiedFaces) => copiedFaces.Count > 0 && copy.PushPull(copiedFaces, distance) ? copy : null);
                ok = result != null;
            }
            if (actionIsSet)
            {
                if (result != null) preview.Show(FeedBack, ModifyShellHelper.NewFaces(shell, new Shell[] { result }));
                else preview.Clear();
            }
            return ok;
        }
        /// <inheritdoc/>
        public override void OnDone()
        {
            if (result == null) Recalc(); // e.g. when the values were set by code and no input changed
            preview.Clear();
            if (result != null) ModifyShellHelper.Replace(Frame.Project, shell, new Shell[] { result });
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
