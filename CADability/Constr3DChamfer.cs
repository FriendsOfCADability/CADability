using CADability.GeoObject;
using System.Collections.Generic;
using System.Linq;

namespace CADability.Actions
{
    /// <summary>
    /// Construction action that chamfers (bevels) edges of a solid or shell. The user picks a reference face, which selects
    /// all its edges, and then optionally single edges of this face; or the action starts with edges preselected, e.g. from
    /// the context menu of a selection, and the reference face is optional. The first distance is measured on the reference
    /// face, the second on the other face of each edge; equal distances give a 45° chamfer. Without a reference face the
    /// first distance is measured on the primary face of each edge, which is only relevant for unequal distances. The edges
    /// are chamfered per shell with <see cref="ChamferEdges"/>, the chamfers are shown as a preview while the input changes,
    /// and when the action is done the owning shell is replaced by the result in one undo step. Menu id: "MenuId.Chamfer",
    /// from a selection of edges "MenuId.Constr.Solid.SelectedChamfer"; action id "Constr.Chamfer".
    /// </summary>
    public class Constr3DChamfer : ConstructAction
    {
        private GeoObjectInput faceInput;
        private GeoObjectInput edgesInput;
        private LengthInput dist1Input;
        private LengthInput dist2Input;
        private List<Edge> edges;
        private Face theFace;
        private double dist1, dist2;
        private bool dist2Defined; // false: the second distance follows the first one (symmetric chamfer)
        private bool firstClickClearsAll;
        private readonly bool preselected;
        private Dictionary<Shell, Shell> results; // original shell -> chamfered shell, null when there is no valid result
        private readonly ModifyShellHelper.Preview preview = new ModifyShellHelper.Preview();
        private bool actionIsSet; // OnSetAction was called, the feedback can be used

        /// <summary>
        /// Creates the action with no edges preselected: the user picks a reference face and edges in the view.
        /// </summary>
        public Constr3DChamfer()
        {
            edges = new List<Edge>();
        }
        /// <summary>
        /// Creates the action with the given edges already selected, e.g. from the context menu of a selection. The edge
        /// input is then fixed, the reference face is optional, and the focus starts at the first distance. When all edges
        /// belong to one common face, this face is used as the reference face.
        /// </summary>
        /// <param name="preselected">the edges to chamfer</param>
        public Constr3DChamfer(IEnumerable<Edge> preselected)
        {
            edges = new List<Edge>(preselected);
            this.preselected = edges.Count > 0;
            if (edges.Count > 0)
            {   // a common face of all edges, if there is one
                foreach (Face candidate in new Face[] { edges[0].PrimaryFace, edges[0].SecondaryFace })
                {
                    if (candidate != null && edges.All(e => e.PrimaryFace == candidate || e.SecondaryFace == candidate))
                    {
                        theFace = candidate;
                        break;
                    }
                }
            }
        }
        /// <summary>
        /// The distance of the chamfer from the edge on the reference face. Setting it also sets <see cref="Length2"/> as long
        /// as that has not been set explicitly, so that the chamfer is symmetric. Set it before the action is started to provide the value; the user can still change it.
        /// </summary>
        public double Length1
        {
            get { return dist1; }
            set
            {
                if (actionIsSet) dist1Input.ForceValue(value);
                else OnSetDist1(value);
            }
        }
        /// <summary>
        /// The distance of the chamfer from the edge on the other face of each edge.
        /// </summary>
        public double Length2
        {
            get { return dist2; }
            set
            {
                if (actionIsSet) dist2Input.ForceValue(value);
                else OnSetDist2(value);
            }
        }
        /// <summary>
        /// The reference face, on which <see cref="Length1"/> is measured, or null.
        /// </summary>
        public Face ReferenceFace
        {
            get { return theFace; }
        }
        /// <inheritdoc/>
        public override string GetID()
        {
            return "Constr.Chamfer";
        }
        /// <inheritdoc/>
        public override void OnSetAction()
        {
            base.TitleId = "Constr.Chamfer";

            faceInput = new GeoObjectInput("Constr.Chamfer.Face");
            faceInput.FacesOnly = true;
            faceInput.MultipleInput = false;
            faceInput.MouseOverGeoObjectsEvent += new GeoObjectInput.MouseOverGeoObjectsDelegate(OnMouseOverFace);
            faceInput.Optional = preselected; // with preselected edges the reference face only decides which distance goes where

            edgesInput = new GeoObjectInput("Constr.Chamfer.Edges");
            edgesInput.EdgesOnly = true;
            edgesInput.MultipleInput = true;
            edgesInput.MouseOverGeoObjectsEvent += new GeoObjectInput.MouseOverGeoObjectsDelegate(OnMouseOverEdges);
            edgesInput.Optional = true; // a face must be given, then all its edges are taken and the action can already be
            // finished. Single edges can still be picked by clicking on them

            dist1Input = new LengthInput("Constr.Chamfer.Dist1");
            dist1Input.SetLengthEvent += new LengthInput.SetLengthDelegate(OnSetDist1);
            dist1Input.GetLengthEvent += new LengthInput.GetLengthDelegate(OnGetDist1);
            if (dist1 <= 0.0) dist1Input.DefaultLength = ConstrDefaults.DefaultCutOffLength; // a value set by code is kept
            dist1Input.ForwardMouseInputTo = edgesInput;

            dist2Input = new LengthInput("Constr.Chamfer.Dist2");
            dist2Input.SetLengthEvent += new LengthInput.SetLengthDelegate(OnSetDist2);
            dist2Input.GetLengthEvent += new LengthInput.GetLengthDelegate(OnGetDist2);
            dist2Input.Optional = true; // without an explicit value the chamfer is symmetric

            base.SetInput(faceInput, edgesInput, dist1Input, dist2Input);
            base.OnSetAction();
            actionIsSet = true;
            firstClickClearsAll = false;
            if (preselected)
            {
                if (theFace != null) faceInput.SetGeoObject(new IGeoObject[] { theFace }, theFace);
                edgesInput.SetGeoObject(edges.Select(e => e.Curve3D as IGeoObject).Where(go => go != null).ToArray(), null);
                foreach (Edge edge in edges)
                {
                    if (edge.Curve3D != null) FeedBack.AddSelected(edge.Curve3D);
                }
                edgesInput.Fixed = true;
                SetFocus(dist1Input, false);
                Recalc();
            }
        }
        double OnGetDist1()
        {
            return dist1;
        }
        bool OnSetDist1(double Length)
        {
            if (Length > 0.0)
            {
                dist1 = Length;
                if (!dist2Defined) dist2 = dist1;
                return Recalc();
            }
            return false;
        }
        double OnGetDist2()
        {
            return dist2;
        }
        bool OnSetDist2(double Length)
        {
            if (Length > 0.0)
            {
                dist2 = Length;
                dist2Defined = true;
                return Recalc();
            }
            return false;
        }
        bool OnMouseOverEdges(ConstructAction.GeoObjectInput sender, IGeoObject[] TheGeoObjects, bool up)
        {
            if (theFace == null) return false;
            bool ok = false;
            Edge toSelect = null;
            for (int i = 0; i < TheGeoObjects.Length; ++i)
            {
                if (TheGeoObjects[i].Owner is Edge)
                {
                    Edge edge = TheGeoObjects[i].Owner as Edge;
                    if (edge.PrimaryFace == theFace || edge.SecondaryFace == theFace)
                    {
                        ok = true;
                        if (up)
                        {
                            if (firstClickClearsAll)
                            {
                                firstClickClearsAll = false;
                                foreach (Edge e in edges)
                                {
                                    IGeoObject go = e.Curve3D;
                                    if (go != null)
                                    {
                                        base.FeedBack.RemoveSelected(go);
                                    }
                                }
                                edges.Clear();
                            }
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
                                edgesInput.Optional = true;
                            }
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
                    edgesInput.SetGeoObject(sel.ToArray(), toSelect.Curve3D);
                else
                    edgesInput.SetGeoObject(sel.ToArray(), null);
                Recalc();
            }
            return ok;
        }
        bool OnMouseOverFace(ConstructAction.GeoObjectInput sender, IGeoObject[] TheGeoObjects, bool up)
        {
            bool ok = false;
            for (int i = 0; i < TheGeoObjects.Length; ++i)
            {
                if (TheGeoObjects[i] is Face face && face.Owner is Shell)
                {
                    if (preselected)
                    {   // the reference face for the preselected edges must be a face of these edges
                        if (!edges.Any(e => e.PrimaryFace == face || e.SecondaryFace == face)) continue;
                        ok = true;
                        if (up)
                        {
                            theFace = face;
                            Recalc();
                        }
                        break;
                    }
                    ok = true;
                    if (up)
                    {
                        theFace = face;
                        foreach (Edge edge in edges)
                        {
                            base.FeedBack.RemoveSelected(edge.Curve3D);
                        }
                        edges.Clear();
                        edges.AddRange(theFace.AllEdges.Where(e => e.SecondaryFace != null)); // open edges cannot be chamfered
                        List<IGeoObject> geoObjects = new List<IGeoObject>();
                        foreach (Edge edge in edges)
                        {
                            IGeoObject go = edge.Curve3D;
                            if (go != null)
                            {
                                base.FeedBack.AddSelected(go);
                                geoObjects.Add(go);
                            }
                        }
                        edgesInput.SetGeoObject(geoObjects.ToArray(), null);
                        firstClickClearsAll = true;
                        Recalc();
                    }
                    break;
                }
            }
            return ok;
        }
        /// <summary>
        /// Chamfers the selected edges, each shell on a copy, and shows the chamfers as a preview. Returns false when the
        /// edges of a shell cannot be chamfered with the current distances.
        /// </summary>
        private bool Recalc()
        {
            results = null;
            bool ok = true;
            if (dist1 > 0.0 && edges.Count > 0)
            {
                double d2 = dist2 > 0.0 ? dist2 : dist1;
                Dictionary<Shell, Shell> res = new Dictionary<Shell, Shell>();
                foreach (IGrouping<Shell, Edge> group in edges.GroupBy(e => ModifyShellHelper.ShellOf(e)))
                {
                    if (group.Key == null) continue;
                    Shell chamfered = ModifyShellHelper.OnCopy(group.Key, group, (copy, copiedEdges, faceMap) =>
                    {
                        Face reference = null;
                        if (theFace != null) faceMap.TryGetValue(theFace, out reference); // theFace may belong to another shell
                        return new ChamferEdges(copy, copiedEdges, dist1, d2, reference).Execute();
                    });
                    if (chamfered != null) res[group.Key] = chamfered;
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
    }
}
