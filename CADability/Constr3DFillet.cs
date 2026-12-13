using CADability.GeoObject;
using System.Collections.Generic;
using System.Linq;

namespace CADability.Actions
{
    /// <summary>
    /// Construction action that rounds (fillets) edges of a solid or shell with a constant radius. The user picks
    /// edges one by one, or all edges of a face, or all edges of a shell or solid, and enters the radius. Convex and
    /// concave edges, straight and curved ones, connected or not, are rounded together per shell with
    /// <see cref="ShellExtensions.RoundEdges"/>; the fillets are shown as a preview while the input changes. When the
    /// action is done, the owning shell is replaced by the result in one undo step. Menu id: "MenuId.Fillet", from a
    /// selection of edges "MenuId.Constr.Solid.SelectedFillet"; action id "Constr.Fillet".
    /// </summary>
    public class Constr3DFillet : ConstructAction
    {
        private GeoObjectInput geoObjectInput;
        private GeoObjectInput faceInput;
        private GeoObjectInput shellInput;
        private LengthInput radiusInput;
        private List<Edge> edges;
        private double radius;
        private Dictionary<Shell, Shell> results; // original shell -> rounded shell, null when there is no valid result
        private readonly ModifyShellHelper.Preview preview = new ModifyShellHelper.Preview();
        private bool actionIsSet; // OnSetAction was called, the feedback can be used

        /// <summary>
        /// Creates the action with no edges preselected; the user picks them in the view.
        /// </summary>
        public Constr3DFillet()
        {
            edges = new List<Edge>();
        }

        /// <summary>
        /// Creates the action with the given edges already selected, e.g. from the context menu of a selection. The edge
        /// input is then fixed and the focus starts at the radius input.
        /// </summary>
        /// <param name="preselected">The edges to round</param>
        public Constr3DFillet(IEnumerable<Edge> preselected)
        {
            edges = new List<Edge>(preselected);
        }

        /// <summary>
        /// The radius of the fillet. Set it before the action is started to provide the value, e.g. together with the
        /// preselected edges; the user can still change it in the radius input.
        /// </summary>
        public double Radius
        {
            get { return radius; }
            set
            {
                if (actionIsSet) radiusInput.ForceValue(value); // shows the value and calls OnSetRadius
                else OnSetRadius(value);
            }
        }

        /// <inheritdoc/>
        public override void OnSetAction()
        {
            base.TitleId = "Constr.Fillet";

            geoObjectInput = new GeoObjectInput("Constr.Fillet.Edges");
            geoObjectInput.EdgesOnly = true;
            geoObjectInput.MultipleInput = true;
            geoObjectInput.MouseOverGeoObjectsEvent += new GeoObjectInput.MouseOverGeoObjectsDelegate(OnMouseOverEdges);
            // we would need a mass selection (rectangular selection) for GeoObjectInput

            faceInput = new GeoObjectInput("Constr.Fillet.Face");
            faceInput.FacesOnly = true;
            faceInput.Optional = true;
            faceInput.MultipleInput = false;
            faceInput.MouseOverGeoObjectsEvent += new GeoObjectInput.MouseOverGeoObjectsDelegate(OnMouseOverFace);

            shellInput = new GeoObjectInput("Constr.Fillet.Shell");
            shellInput.Optional = true;
            shellInput.MultipleInput = false;
            shellInput.MouseOverGeoObjectsEvent += new GeoObjectInput.MouseOverGeoObjectsDelegate(OnMouseOverShell);

            radiusInput = new LengthInput("Constr.Fillet.Radius");
            radiusInput.SetLengthEvent += new LengthInput.SetLengthDelegate(OnSetRadius);
            radiusInput.GetLengthEvent += new LengthInput.GetLengthDelegate(OnGetRadius);
            if (radius <= 0.0) radiusInput.DefaultLength = ConstrDefaults.DefaultRoundRadius; // a radius set by code is kept
            radiusInput.ForwardMouseInputTo = geoObjectInput;

            base.SetInput(geoObjectInput, faceInput, shellInput, radiusInput);
            base.OnSetAction();
            actionIsSet = true;

            if (edges.Count > 0)
            {
                geoObjectInput.SetGeoObject(edges.Select(e => e.Curve3D as IGeoObject).ToArray(), edges[0].Curve3D);
                geoObjectInput.Fixed = true;
                SetFocus(radiusInput, false);
                Recalc(); // preview of the preselected edges with the start radius
            }
        }

        double OnGetRadius()
        {
            return radius;
        }

        bool OnSetRadius(double Length)
        {
            if (Length > 0.0)
            {
                radius = Length;
                return Recalc();
            }
            return false;
        }

        bool OnMouseOverEdges(ConstructAction.GeoObjectInput sender, IGeoObject[] TheGeoObjects, bool up)
        {
            bool ok = false;
            Edge toSelect = null;
            for (int i = 0; i < TheGeoObjects.Length; ++i)
            {
                if (TheGeoObjects[i].Owner is Edge)
                {
                    ok = true;
                    if (up)
                    {
                        Edge edge = TheGeoObjects[i].Owner as Edge;
                        if (edges.Contains(edge))
                        {
                            edges.Remove(edge);
                            base.FeedBack.RemoveSelected(edge.Curve3D);
                        }
                        else
                        {
                            toSelect = edge;
                            edges.Add(edge);
                            base.FeedBack.AddSelected(edge.Curve3D);
                            geoObjectInput.Optional = true;
                        }
                    }
                }
            }
            if (up)
            {
                List<IGeoObject> sel = new List<IGeoObject>();
                for (int i = 0; i < edges.Count; ++i)
                {
                    sel.Add(edges[i].Curve3D);
                }
                if (toSelect != null)
                    geoObjectInput.SetGeoObject(sel.ToArray(), toSelect.Curve3D);
                else
                    geoObjectInput.SetGeoObject(sel.ToArray(), null);
                Recalc();
            }
            return ok;
        }

        bool OnMouseOverFace(ConstructAction.GeoObjectInput sender, IGeoObject[] TheGeoObjects, bool up)
        {
            bool ok = false;
            for (int i = 0; i < TheGeoObjects.Length; ++i)
            {
                if (TheGeoObjects[i] is Face)
                {
                    ok = true;
                    if (up)
                    {
                        Face theFace = (TheGeoObjects[i] as Face);
                        List<Edge> edgesTemp = new List<Edge>(theFace.AllEdges);
                        List<IGeoObject> geoObjects = new List<IGeoObject>();
                        foreach (Edge edge in edgesTemp)
                        {
                            IGeoObject go = edge.Curve3D;
                            if (go != null)
                            {
                                // base.FeedBack.AddSelected(go);
                                if (edges.Contains(edge))
                                {
                                    edges.Remove(edge);
                                    base.FeedBack.RemoveSelected(edge.Curve3D);
                                }
                                else
                                {
                                    edges.Add(edge);
                                    base.FeedBack.AddSelected(edge.Curve3D);
                                    geoObjectInput.Optional = true;
                                }
                                geoObjects.Add(go);
                            }
                        }
                        geoObjectInput.SetGeoObject(geoObjects.ToArray(), null);
                        Recalc();
                    }
                }
            }
            return ok;
        }

        bool OnMouseOverShell(ConstructAction.GeoObjectInput sender, IGeoObject[] TheGeoObjects, bool up)
        {
            bool ok = false;
            for (int i = 0; i < TheGeoObjects.Length; ++i)
            {
                if ((TheGeoObjects[i] is Solid) || (TheGeoObjects[i] is Shell))
                {
                    ok = true;
                    if (up)
                    {
                        List<Edge> edgesTemp;
                        if (TheGeoObjects[i] is Solid)
                        {
                            Solid theSolid = (TheGeoObjects[i] as Solid);
                            edgesTemp = new List<Edge>(theSolid.Edges);
                        }
                        else
                        {
                            Shell theShell = (TheGeoObjects[i] as Shell);
                            edgesTemp = new List<Edge>(theShell.Edges);

                        }
                        List<IGeoObject> geoObjects = new List<IGeoObject>();
                        foreach (Edge edge in edgesTemp)
                        {
                            IGeoObject go = edge.Curve3D;
                            if (go != null)
                            {
                                // base.FeedBack.AddSelected(go);
                                if (edges.Contains(edge))
                                {
                                    edges.Remove(edge);
                                    base.FeedBack.RemoveSelected(edge.Curve3D);
                                }
                                else
                                {
                                    if (edge.SecondaryFace != null)
                                    {
                                        edges.Add(edge);
                                        base.FeedBack.AddSelected(edge.Curve3D);
                                        geoObjectInput.Optional = true;
                                    }
                                }
                                geoObjects.Add(go);
                            }
                        }
                        geoObjectInput.SetGeoObject(geoObjects.ToArray(), null);
                        Recalc();
                    }
                }
            }
            return ok;
        }

        /// <inheritdoc/>
        public override string GetID()
        {
            return "Constr.Fillet";
        }
        /// <inheritdoc/>
        public override void OnDone()
        {
            if (results == null) Recalc(); // e.g. when the values were set by code and no input changed
            preview.Clear();
            if (results != null)
            {
                using (Frame.Project.Undo.UndoFrame) // one undo step, even when edges of several shells were modified
                {
                    foreach (KeyValuePair<Shell, Shell> kv in results)
                    {
                        ModifyShellHelper.Replace(Frame.Project, kv.Key, new Shell[] { kv.Value });
                    }
                }
            }
            base.OnDone();
        }
        /// <inheritdoc/>
        public override void OnRemoveAction()
        {
            preview.Clear();
            base.OnRemoveAction();
        }

        /// <summary>
        /// Rounds the selected edges, each shell on a copy, with <see cref="ShellExtensions.RoundEdges"/>, and shows the
        /// fillets as a preview. The edges of a shell are rounded together, connected or not. Returns false when the
        /// edges of a shell cannot be rounded with the current radius.
        /// </summary>
        private bool Recalc()
        {
            results = null;
            bool ok = true;
            if (radius > 0.0 && edges.Count > 0)
            {
                Dictionary<Shell, Shell> res = new Dictionary<Shell, Shell>();
                foreach (IGrouping<Shell, Edge> group in edges.GroupBy(e => ModifyShellHelper.ShellOf(e)))
                {
                    if (group.Key == null) continue;
                    Shell rounded = ModifyShellHelper.OnCopy(group.Key, group, (copy, copiedEdges, faceMap) => copy.RoundEdges(copiedEdges, radius));
                    if (rounded != null) res[group.Key] = rounded;
                    else ok = false;
                }
                if (ok && res.Count > 0) results = res;
            }
            if (actionIsSet)
            {
                if (results != null) preview.Show(FeedBack, results.SelectMany(kv => ModifyShellHelper.NewFaces(kv.Key, new Shell[] { kv.Value })));
                else preview.Clear();
            }
            return ok;
        }
    }
}
