using CADability.Actions;
using CADability.Attribute;
using CADability.Substitutes;
using CADability.UserInterface;
using MathNet.Numerics;
using System;
using System.Text;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Serialization;
using System.Threading.Tasks;

namespace CADability.GeoObject
{
    class ShowPropertySolid : PropertyEntryImpl, IGeoObjectShowProperty, ICommandHandler
    {
        private Solid solid;
        private IPropertyEntry[] attributeProperties; // Anzeigen für die Attribute (Ebene, Farbe u.s.w)
        public ShowPropertySolid(Solid solid, IFrame frame)
            : base(frame)
        {
            this.solid = solid;
            resourceIdInternal = "Solid.Object";
            attributeProperties = solid.GetAttributeProperties(frame);
        }
        #region IShowPropertyImpl overrides
        public override PropertyEntryType Flags => PropertyEntryType.ContextMenu | PropertyEntryType.Selectable | PropertyEntryType.GroupTitle | PropertyEntryType.HasSubEntries;
        private IPropertyEntry[] subEntries;
        public override IPropertyEntry[] SubItems
        {
            get
            {
                if (subEntries == null)
                {
                    List<IPropertyEntry> se = new List<IPropertyEntry>();
#if DEBUG
                    IntegerProperty dbghashcode = new IntegerProperty(solid.UniqueId, "Debug.Hashcode");
                    se.Add(dbghashcode);
#endif
                    se.Add(new NameProperty(this.solid, "Name", "Solid.Name"));
                    DoubleProperty vol = new DoubleProperty(base.Frame, "Solid.Volume");
                    vol.SetDouble(0.0);
                    vol.ReadOnly = true;
                    se.Add(vol);
                    // parametric properties are part of the shell. But we show them at the solid, which seems more natural
                    List<IPropertyEntry> pps = new List<IPropertyEntry>();
                    GroupProperty gpParametricProperties = new GroupProperty("Solid.ParametricProperties", pps.ToArray());
                    foreach (Shell shell in solid.Shells)
                    {
                        List<IPropertyEntry> shellProperties = shell.GetParameterProperties(Frame, gpParametricProperties);
                        pps.AddRange(shellProperties);
                    }
                    if (pps.Count > 0)
                    {
                        gpParametricProperties.SetSubEntries(pps.ToArray());
                        se.Add(gpParametricProperties);
                    }
                    pps = new List<IPropertyEntry>();
                    GroupProperty gpFeatureProperties = new GroupProperty("Solid.FeatureProperties", pps.ToArray());
                    foreach (Shell shell in solid.Shells)
                    {
                        List<IPropertyEntry> shellFeatureProperties = shell.GetFeatureProperties(Frame, gpFeatureProperties);
                        pps.AddRange(shellFeatureProperties);
                    }
                    if (pps.Count > 0)
                    {
                        gpFeatureProperties.SetSubEntries(pps.ToArray());
                        se.Add(gpFeatureProperties);
                    }
                    foreach (Shell shell in solid.Shells)
                    {
                        IPropertyEntry sp = shell.GetShowProperties(base.Frame);
                        sp.ReadOnly = true;
                        se.Add(sp);
                    }
                    se.AddRange(attributeProperties);
                    subEntries = se.ToArray();
                    for (int i = 0; i < subEntries.Length; i++)
                    {
                        subEntries[i].Parent = this;
                    }
                    Task task = Task.Run(() => { vol.SetDouble(solid.Volume(0.0)); });
                }
                return subEntries;
            }
        }

        public override MenuWithHandler[] ContextMenu
        {
            get
            {
                List<MenuWithHandler> items = new List<MenuWithHandler>(MenuResource.LoadMenuDefinition("MenuId.Object.Solid", false, this));
                CreateContextMenueEvent?.Invoke(this, items);
                solid.GetAdditionalContextMenue(this, Frame, items);
                return items.ToArray();
            }
        }
        #endregion
        #region IGeoObjectShowProperty Members

        public event CreateContextMenueDelegate CreateContextMenueEvent;
        IGeoObject IGeoObjectShowProperty.GetGeoObject()
        {
            return solid;
        }

        string IGeoObjectShowProperty.GetContextMenuId()
        {
            return "MenuId.Object.Solid";
        }

        #endregion
        #region ICommandHandler Members

        bool ICommandHandler.OnCommand(string MenuId)
        {
            switch (MenuId)
            {
                case "MenuId.Explode":
                    if (Frame.ActiveAction is SelectObjectsAction)
                    {
                        using (Frame.Project.Undo.UndoFrame)
                        {
                            IGeoObjectOwner addTo = solid.Owner;
                            if (addTo == null) addTo = Frame.ActiveView.Model;
                            GeoObjectList toSelect = solid.Decompose();
                            addTo.Remove(solid);
                            for (int i = 0; i < toSelect.Count; ++i)
                            {
                                addTo.Add(toSelect[i]);
                            }
                            SelectObjectsAction soa = Frame.ActiveAction as SelectObjectsAction;
                            soa.SetSelectedObjects(toSelect); // alle Teilobjekte markieren
                        }
                    }
                    return true;
                case "MenuId.SplitByPlane":
                    {
                        Frame.SetAction(new SplitSolidByPlane(solid));
                    }
                    return true;
            }
            return false;
        }

        bool ICommandHandler.OnUpdateCommand(string MenuId, CommandState CommandState)
        {
            switch (MenuId)
            {
                case "MenuId.Explode":
                    CommandState.Enabled = true; // naja isses ja immer
                    return true;
                case "MenuId.SplitByPlane":
                    CommandState.Enabled = true; // naja isses ja immer
                    return true;
            }
            return false;
        }
        void ICommandHandler.OnSelected(MenuWithHandler selectedMenuItem, bool selected) { }

        #endregion
    }


    /// <summary>
    /// A Solid is a <see cref="IGeoObject"/> implementation that represents a solid body.
    /// Its main data is a collection of oriented faces. The normal vector on any point of the face
    /// points to the outside of the body. Solids have one set of faces that represent the outer hull
    /// and any number of cavities that reside totally inside the outer hull. All cavyties are disjoint.
    /// </summary>
    [Serializable()]
    public class Solid : IGeoObjectImpl, ISerializable, IColorDef, IGetSubShapes, IGeoObjectOwner, IDeserializationCallback, IJsonSerialize, IJsonSerializeDone, IExportStep
    {
        internal static bool octTreeAlsoCheckInside = false; // global setting: auch das innere der Solids für den octTree überprüfen (Anforderung von Hilgers)
        private Shell[] shells; // List of Shells defining this Solid. The first (and in most cases only) entry is the outer hull, the following are non intersecting inner holes (faces oriented to point into the inside of the hole)
        private string name; // aus STEP oder IGES kommen benannte solids (Shells, Faces?)
        [FlagsAttribute] internal enum Flags { oriented = 1, unchanged = 2 };
        internal Flags flags;
        private Edge[] edges; // secondary data, not serialized
        /// <summary>
        /// Returns all the edges of all shells of this solid. Each edge is unique in the array
        /// but may belong to two different faces.
        /// </summary>
        public Edge[] Edges
        {
            get
            {
                if (edges == null)
                {
                    HashSet<Edge> edgelist = new HashSet<Edge>();
                    foreach (Shell shell in shells)
                    {
                        foreach (Face fc in shell.Faces)
                        {
                            foreach (Edge ed in fc.AllEdges)
                            {
                                edgelist.Add(ed);
                            }
                        }
                    }
                    edges = new Edge[edgelist.Count];
                    edgelist.CopyTo(edges, 0);
                }
                return edges;
            }
        }
        #region polymorph construction
        /// <summary>
        /// Signature of <see cref="Constructor"/>.
        /// </summary>
        /// <returns>the new solid</returns>
        public delegate Solid ConstructionDelegate();
        /// <summary>
        /// When set, <see cref="Construct"/> calls this delegate instead of creating a <see cref="Solid"/>, so that an
        /// application can substitute a derived class for every solid CADability creates (also when reading files).
        /// </summary>
        public static ConstructionDelegate Constructor;
        /// <summary>
        /// Creates an empty solid, or an instance of the class <see cref="Constructor"/> provides. Set its shell with
        /// <see cref="SetShell"/>, or use <see cref="MakeSolid(Shell)"/>, which does both.
        /// </summary>
        /// <returns>the new solid</returns>
        public static Solid Construct()
        {
            if (Constructor != null) return Constructor();
            return new Solid();
        }
        /// <summary>
        /// Signature of <see cref="Constructed"/>.
        /// </summary>
        /// <param name="justConstructed">the solid whose constructor has just run</param>
        public delegate void ConstructedDelegate(Solid justConstructed);
        /// <summary>
        /// When set, this delegate is called at the end of the <see cref="Solid"/> constructor for every new solid, e.g. to
        /// attach user data to it.
        /// </summary>
        public static ConstructedDelegate Constructed;
        #endregion
        /// <summary>
        /// Creates an empty solid without shells. Not for direct use: call <see cref="Construct"/>, which honours
        /// <see cref="Constructor"/>, and set the shell afterwards.
        /// </summary>
        protected Solid()
            : base()
        {
            if (Constructed != null) Constructed(this);
        }
        /// <summary>
        /// Returns a list of all shells that bound this solid. In most cases there is only a single shell.
        /// If there is more than one shell the shell with index 0 is the outer hull and all subsequent shells
        /// describe cavyties that reside totally inside the outer hull.
        /// </summary>
        public Shell[] Shells
        {
            get
            {
                return shells;
            }
        }
        /// <summary>
        /// The outer shell of the solid, i.e. <see cref="Shells"/>[0].
        /// </summary>
        public Shell Shell => Shells[0];
        private void OnWillChange(IGeoObject Sender, GeoObjectChange Change)
        {
            if (isChanging == 0)
            {
                FireWillChange(Change);
            }
        }
        private void OnDidChange(IGeoObject Sender, GeoObjectChange Change)
        {
            if (isChanging == 0)
            {
                FireDidChange(Change);
            }
        }
        /// <summary>
        /// Sets the (outer) shell of this solid, replacing all previous shells. The shell must be closed (no
        /// <see cref="Shell.OpenEdges"/>) and oriented outward to form a valid solid; this is not checked here.
        /// The solid becomes the owner of the shell.
        /// </summary>
        /// <param name="sh">the shell that bounds the solid</param>
        public void SetShell(Shell sh)
        {
            if (shells != null)
            {
                for (int i = 0; i < shells.Length; i++)
                {
                    shells[i].WillChangeEvent -= new ChangeDelegate(OnWillChange);
                    shells[i].DidChangeEvent -= new ChangeDelegate(OnDidChange);
                }
            }
            if (Shells != null && Shells.Length > 0)
            {
                using (new Changing(this, "SetShell", Shells[0]))
                {
                    shells = new Shell[] { sh };
                    sh.Owner = this;
                    edges = null;
                }
            }
            else
            {
                shells = new Shell[] { sh };
                sh.Owner = this;
                edges = null;
            }
            for (int i = 0; i < shells.Length; i++)
            {
                shells[i].WillChangeEvent += new ChangeDelegate(OnWillChange);
                shells[i].DidChangeEvent += new ChangeDelegate(OnDidChange);
            }
        }
        /// <summary>
        /// Removes <paramref name="sh"/> from this solid, if it is the outer shell (the first one): the solid is left without
        /// shells and no longer listens to the change events of the shell. The change is undoable (it is the reverse of
        /// <see cref="SetShell"/>). Other shells are ignored.
        /// </summary>
        /// <param name="sh">the shell to remove</param>
        protected void RemoveShell(Shell sh)
        {
            if (Shells.Length > 0 && sh == Shells[0])
            {
                sh.WillChangeEvent -= new ChangeDelegate(OnWillChange);
                sh.DidChangeEvent -= new ChangeDelegate(OnDidChange);
                using (new Changing(this, "SetShell", sh))
                {
                    shells = new Shell[0];
                    edges = null;
                }
            }
        }
        /// <summary>
        /// Creates a solid bound by the given closed shell (see <see cref="SetShell"/>). The solid takes the colour of the
        /// shell. Shells come from the modelling methods in <see cref="Make3D"/> (e.g. <see cref="Make3D.SewFaces"/>) or from
        /// the imports; check <see cref="Shell.OpenEdges"/> to make sure the shell is closed before making a solid of it.
        /// </summary>
        /// <param name="sh">the closed shell</param>
        /// <returns>the solid</returns>
        public static Solid MakeSolid(Shell sh)
        {
            Solid res = Solid.Construct();
            res.SetShell(sh);
            res.colorDef = sh.ColorDef;
            return res;
        }
        /// <summary>
        /// Creates a solid bounded by the outer shell <paramref name="outer"/> and the <paramref name="cavities"/>, closed
        /// shells inside it with their faces pointing into the cavity. They do not cross each other or the outer shell, but
        /// a cavity may touch the outer shell in a line or a point (see <see cref="Subtract"/>).
        /// This is not checked. The solid becomes the owner of the shells.
        /// </summary>
        internal static Solid MakeSolid(Shell outer, Shell[] cavities)
        {
            Solid res = MakeSolid(outer);
            if (cavities == null || cavities.Length == 0) return res;
            res.shells = new Shell[cavities.Length + 1];
            res.shells[0] = outer;
            Array.Copy(cavities, 0, res.shells, 1, cavities.Length);
            for (int i = 1; i < res.shells.Length; i++)
            {
                res.shells[i].Owner = res;
                res.shells[i].WillChangeEvent += new ChangeDelegate(res.OnWillChange);
                res.shells[i].DidChangeEvent += new ChangeDelegate(res.OnDidChange);
            }
            res.edges = null;
            return res;
        }
        /// <summary>
        /// Replaces the faces of the shell <paramref name="sh"/>, which must be one of the shells of this solid, so that the
        /// change can be undone. Used by the modelling actions to apply the result of a boolean operation to the solid.
        /// </summary>
        /// <param name="sh">the shell to modify</param>
        /// <param name="faces">the new faces of the shell</param>
        public void SetFaces(Shell sh, Face[] faces)
        {   // nur wg. Undo
            Face[] clonedFaces = (Face[])sh.Faces.Clone();
            Dictionary<Edge, Edge> clonedEdges = new Dictionary<Edge, Edge>();
            Dictionary<Vertex, Vertex> clonedVertices = new Dictionary<Vertex, Vertex>();
            for (int i = 0; i < clonedFaces.Length; i++)
            {
                clonedFaces[i] = clonedFaces[i].Clone(clonedEdges, clonedVertices);
            }
            using (new Changing(this, "SetFaces", sh, clonedFaces))
            {
                sh.SetFaces(faces);
            }
        }
        /// <summary>
        /// The name of the solid.
        /// </summary>
        public string Name
        {
            get
            {
                return name;
            }
            set
            {
                using (new Changing(this, false, true, "Name", name))
                {
                    name = value;
                }
            }
        }
        /// <summary>
        /// The <see cref="Name"/> of the solid, or an empty string when it has none.
        /// </summary>
        public string NameOrEmpty
        {
            get
            {
                if (name == null) return "";
                else return name;
            }
        }
        /// <summary>
        /// Returns the curves that result from a planar intersection of this shell with the provided plane.
        /// The curves are properly clipped.
        /// </summary>
        /// <param name="pl">The plane to intersect with</param>
        /// <returns>Array of intersection curves</returns>
        public ICurve[] GetPlaneIntersection(PlaneSurface pl)
        {
            List<ICurve> res = new List<ICurve>();
            foreach (Shell shell in shells)
            {
                res.AddRange(shell.GetPlaneIntersection(pl));
            }
            return res.ToArray();
        }
        /// <summary>
        /// Returns the volume of this solid. The calculation is based on a triangulation of the faces with the provided
        /// <paramref name="precision"/> (see <see cref="Face.GetTriangulation"/>: the edges deviate by up to that value, the
        /// triangles inside the faces by about five times that value). When a face cannot be triangulated that finely, a coarser
        /// precision is used, see <see cref="Shell.Volume(double)"/>.
        /// </summary>
        /// <param name="precision">The precision of the triangulation</param>
        public double Volume(double precision)
        {
            double v = 0.0;
            for (int i = 0; i < shells.Length; i++)
            {
                v += shells[i].Volume(precision);
            }
            return v;
        }
        #region IGeoObject Members
        /// <inheritdoc/>
        public override IPropertyEntry GetShowProperties(IFrame Frame)
        {
            return new ShowPropertySolid(this, Frame);
        }
        /// <inheritdoc/>
        public override void Modify(ModOp m)
        {
            // wir gehen hier davon aus, dass die einzelnen Shells voneinander unabhängig sind,
            // d.h. keine gemeinsamen Kanten oder Faces besitzen. Wäre dem aber so,
            // so würden die Kanten oder Faces mehrfach modifiziert, was natürlich falsch wäre
            using (new Changing(this, "ModifyInverse", m))
            {
                // When m reverses the orientation, we reverse it back again. In contrast to Shell, where you can reverse the orientation
                // with Modify(), you cannot reverse the orientation of a solid with Modify(). Shells may be open or may describe holes in a Solid,
                // Solids are always considered to be finite, the outer shell is outward oriented.
                for (int i = 0; i < shells.Length; ++i)
                {
                    shells[i].Modify(m);
                    if (m.Determinant < 0)
                    {
                        shells[i].ReverseOrientation();
                    }
                }
            }
        }

        /// <inheritdoc/>
        public override IGeoObject Clone()
        {
            // auch hier gehen wir von unabhängigen Shells aus, die keine gemeinsamen Faces oder Edges haben
            // das sollte immer so gewährleistet sein!
            Solid res = Solid.Construct();
            res.CopyAttributes(this); // shells gibt es hier noch nicht, damit sollten die ihre Farbe behalten
            if (shells != null)
            {
                res.shells = new Shell[shells.Length];
                for (int i = 0; i < shells.Length; ++i)
                {
                    res.shells[i] = shells[i].Clone() as Shell;
                    res.shells[i].Owner = res;
                }
            }
            res.name = name;
            return res;
        }
        /// <summary>
        /// Clones this solid like <see cref="Clone()"/> and reports which face, edge and vertex of the clone
        /// corresponds to which one of this solid (original -> clone). Use it when a face or edge of this solid
        /// has been selected and the same face or edge of the copy is needed.
        /// </summary>
        /// <param name="clonedEdges">Filled with the mapping of the edges</param>
        /// <param name="clonedVertices">Filled with the mapping of the vertices</param>
        /// <param name="clonedFaces">Filled with the mapping of the faces</param>
        /// <returns>The cloned solid</returns>
        public Solid Clone(Dictionary<Edge, Edge> clonedEdges, Dictionary<Vertex, Vertex> clonedVertices, Dictionary<Face, Face> clonedFaces)
        {
            Solid res = Solid.Construct();
            res.CopyAttributes(this); // before the shells exist, so that the faces keep their own colors (see Clone())
            if (shells != null)
            {
                res.shells = new Shell[shells.Length];
                for (int i = 0; i < shells.Length; ++i)
                {
                    res.shells[i] = shells[i].Clone(clonedEdges, clonedVertices, clonedFaces);
                    res.shells[i].Owner = res;
                }
            }
            res.name = name;
            return res;
        }
        /// <summary>
        /// Overrides <see cref="CADability.GeoObject.IGeoObjectImpl.CopyGeometry (IGeoObject)"/>
        /// </summary>
        /// <param name="ToCopyFrom"></param>
        public override void CopyGeometry(IGeoObject ToCopyFrom)
        {
            Solid cc = ToCopyFrom as Solid;
            using (new Changing(this))
            {
                for (int i = 0; i < shells.Length; ++i)
                {
                    shells[i].CopyGeometryNoEdges(cc.shells[i]);
                }
                for (int i = 0; i < Edges.Length; ++i)
                {
                    edges[i].RecalcCurve3D();
                }
            }
        }
        /// <inheritdoc/>
        public override void FindSnapPoint(SnapPointFinder spf)
        {
            foreach (Shell shell in shells)
            {
                shell.FindSnapPoint(spf);
            }
        }
        /// <inheritdoc/>
        public override BoundingCube GetBoundingCube()
        {
            BoundingCube res = BoundingCube.EmptyBoundingCube;
            for (int i = 0; i < shells.Length; ++i)
            {
                res.MinMax(shells[i].GetBoundingCube());
            }
            return res;
        }
        /// <inheritdoc/>
        public override void PaintTo3DList(IPaintTo3D paintTo3D, ICategorizedDislayLists lists)
        {   // wenn einzelne Faces verschiedene layer haben, dann...?
            if (Layer != null && Layer.Transparency > 0)
                lists.Add(Layer, false, false, this); // in PaintTo3D wirds dann richtig gemacht
            else
                lists.Add(Layer, true, true, this); // in PaintTo3D wirds dann richtig gemacht
            // paintTo3D.PaintSurfaces und paintTo3D.PaintEdges muss richtig eingestellt und zweimal aufgerufen werden
        }
        /// <summary>
        /// Signature of <see cref="OnPaintTo3D"/>.
        /// </summary>
        /// <param name="toPaint">the solid being painted</param>
        /// <param name="paintTo3D">the paint interface to paint to</param>
        /// <returns>true if the handler has painted the solid and the default painting is to be skipped, false to let
        /// CADability paint the solid</returns>
        public delegate bool PaintTo3DDelegate(Solid toPaint, IPaintTo3D paintTo3D);
        /// <summary>
        /// Static hook called at the beginning of <see cref="PaintTo3D(IPaintTo3D)"/> for every solid. Set it to replace or
        /// extend the way solids are displayed; when the handler returns true, the default painting of the shells is skipped.
        /// Null by default.
        /// </summary>
        public static PaintTo3DDelegate OnPaintTo3D;
        /// <inheritdoc/>
        public override void PaintTo3D(IPaintTo3D paintTo3D)
        {
            // hier könnte man noch das "Culling" einschalten
            if (OnPaintTo3D != null && OnPaintTo3D(this, paintTo3D)) return;
            for (int i = 0; i < shells.Length; ++i)
            {
                shells[i].PaintTo3D(paintTo3D);
            }
        }
        /// <inheritdoc/>
        public override void PrepareDisplayList(double precision)
        {
            for (int i = 0; i < Shells.Length; ++i)
            {
                shells[i].PrepareDisplayList(precision);
            }
        }
        /// <inheritdoc/>
        public override Style.EDefaultFor PreferredStyle
        {
            get
            {
                return Style.EDefaultFor.Solids;
            }
        }
        /// <inheritdoc/>
        public override BoundingRect GetExtent(Projection projection, ExtentPrecision extentPrecision)
        {
            BoundingRect res = BoundingRect.EmptyBoundingRect;
            for (int i = 0; i < Shells.Length; ++i)
            {
                res.MinMax(shells[i].GetExtent(projection, extentPrecision));
            }
            return res;
        }
        /// <inheritdoc/>
        public override IQuadTreeInsertableZ GetQuadTreeItem(Projection projection, ExtentPrecision extentPrecision)
        {
            QuadTreeCollection res = new QuadTreeCollection(this, projection);
            for (int i = 0; i < Shells.Length; ++i)
            {
                res.Add(shells[i].GetQuadTreeItem(projection, extentPrecision));
            }
            return res;
        }
        /// <inheritdoc/>
        public override Layer Layer
        {
            get
            {
                return base.Layer;
            }
            set
            {
                base.Layer = value;
                if (shells != null)
                {
                    for (int i = 0; i < shells.Length; ++i)
                    {
                        shells[i].Layer = value;
                    }
                }
            }
        }
        /// <inheritdoc/>
        public override IGeoObject[] OwnedItems
        {
            get
            {
                return Shells;
            }
        }
        /// <inheritdoc/>
        public override string Description
        {
            get
            {
                //if (this.Name != null)
                //{
                //    return StringTable.GetFormattedString("Solid.NamedObject", this.Name);
                //}
                return StringTable.GetString("Solid.Object");
            }
        }
        #endregion
        #region IOctTreeInsertable members
        /// <inheritdoc/>
        public override BoundingCube GetExtent(double precision)
        {
            return GetBoundingCube();
        }
        /// <inheritdoc/>
        public override bool HitTest(ref BoundingCube cube, double precision)
        {
            foreach (Shell sh in Shells)
            {
                if (sh.HitTest(ref cube, precision)) return true;
            }
            if (octTreeAlsoCheckInside)
            {   // es könnte sein, dass die Box ganz innerhalb des Solids liegt
                if (GetBoundingCube().Contains(cube))
                {
                    if (shells[0].Contains(cube.GetCenter())) return true;
                }
            }
            // Edges braucht man doch nicht auch noch, oder?
            return false;
        }
        /// <inheritdoc/>
        public override bool HitTest(Projection projection, BoundingRect rect, bool onlyInside)
        {
            if (onlyInside)
            {
                foreach (Shell sh in Shells)
                {
                    if (!sh.HitTest(projection, rect, onlyInside)) return false;
                }
                return true;
            }
            else
            {
                foreach (Shell sh in Shells)
                {
                    if (sh.HitTest(projection, rect, onlyInside)) return true;
                }
                return false;
            }
        }
        /// <inheritdoc/>
        public override bool HitTest(Projection.PickArea area, bool onlyInside)
        {
            if (onlyInside)
            {
                foreach (Shell sh in Shells)
                {
                    if (!sh.HitTest(area, onlyInside)) return false;
                }
                return true;
            }
            else
            {
                foreach (Shell sh in Shells)
                {
                    if (sh.HitTest(area, onlyInside)) return true;
                }
                return false;
            }
        }
        /// <inheritdoc/>
        public override double Position(GeoPoint fromHere, GeoVector direction, double precision)
        {
            double res = double.MaxValue;
            foreach (Shell sh in Shells)
            {
                double d = sh.Position(fromHere, direction, precision);
                if (d < res) res = d;
            }
            return res;
        }
        #endregion
#if DEBUG
        internal new void Debug()
        {
            // DEBUG
            System.GC.Collect();
            System.GC.WaitForPendingFinalizers();
            DebuggerContainer dbg = new DebuggerContainer();
            for (int i = 0; i < shells.Length; ++i)
            {
                for (int j = 0; j < shells[i].Faces.Length; ++j)
                {
                    Face face = shells[i].Faces[j];
                    dbg.Add(face);
                    double umin, umax, vmin, vmax;
                    face.GetUVBounds(out umin, out umax, out vmin, out vmax);
                    GeoPoint2D uv = new GeoPoint2D((umin + umax) / 2.0, (vmin + vmax) / 2.0);
                    GeoPoint p0 = face.Surface.PointAt(uv);
                    GeoVector d0 = face.Surface.GetNormal(uv);
                    if (!face.OrientedOutward) d0 = -d0;
                    dbg.Add(p0, d0, 10, System.Drawing.Color.Red);
                }
            }
            // DebuggerVisualizer.TestShowVisualizer(dbg);
            // END DEBUG
        }
#endif
        /// <summary>
        /// Forwards <see cref="Shell.FreeCachedMemory"/> to all shells of this solid. Currently nothing is released.
        /// </summary>
        public void FreeCachedMemory()
        {
            for (int i = 0; i < shells.Length; i++)
            {
                shells[i].FreeCachedMemory();
            }
        }
        /// <summary>
        /// Which engine the boolean operations of <see cref="Solid"/> use: true (the default) ShapeIt's
        /// <see cref="BooleanOperation"/>, which fillets, chamfers and PushPull use as well, false the older
        /// <see cref="BRepOperation"/>. BooleanOperation solves every case of the boolean sweep and the tests that
        /// BRepOperation solves, and some more. The old engine stays selectable for one release as a fallback, with the
        /// environment variable CADABILITY_BOOLEAN_ENGINE=BRepOperation, and is removed afterwards.
        /// </summary>
        internal static bool UseBooleanOperation = System.Environment.GetEnvironmentVariable("CADABILITY_BOOLEAN_ENGINE") != "BRepOperation";
        /// <summary>
        /// Unites the two solids and returns the union as a new solid; the operands are not modified. If the solids are
        /// disjunct (they do not overlap, touch or intersect), null is returned. Only the outer shell of each solid takes
        /// part in the operation, cavities (further entries of <see cref="Shells"/>) are ignored. The result has no layer or
        /// colour, use <see cref="Project.SetDefaults"/> or <see cref="IGeoObject.CopyAttributes"/> to set them.
        /// </summary>
        /// <param name="solid1">first solid</param>
        /// <param name="solid2">second solid</param>
        /// <returns>union or null</returns>
        static public Solid Unite(Solid solid1, Solid solid2)
        {
            if (UseBooleanOperation) return BooleanOperation.Unite(solid1, solid2);
            BRepOperation bro = new BRepOperation(solid1.shells[0], solid2.shells[0], BRepOperation.Operation.union);
            Shell[] res = bro.Result();
            if (res.Length == 1)
            {
                return MakeSolid(res[0]);
            }
            else
            {
                return null;
            }
        }
        /// <summary>
        /// Returns the intersection of two solids, i.e. those parts that are common to both solids, as new solids; the
        /// operands are not modified. If the solids are disjunct or only touch, an empty array is returned. There may be
        /// more than one solid as a result. Only the outer shell of each solid takes part in the operation, cavities
        /// (further entries of <see cref="Shells"/>) are ignored. The result has no layer or colour, use
        /// <see cref="Project.SetDefaults"/> or <see cref="IGeoObject.CopyAttributes"/> to set them.
        /// </summary>
        /// <param name="solid1">first solid</param>
        /// <param name="solid2">second solid</param>
        /// <returns>array of common parts, empty when there are none</returns>
        static public Solid[] Intersect(Solid solid1, Solid solid2)
        {
            if (UseBooleanOperation) return BooleanOperation.Intersect(solid1, solid2);
            // hier fehlt noch der Löcherkäse: Solids mit mehreren Shells
            BRepOperation bro = new BRepOperation(solid1.shells[0], solid2.shells[0], BRepOperation.Operation.intersection);
            Shell[] res = bro.Result();
            Solid[] sres = new Solid[res.Length];
            for (int i = 0; i < res.Length; i++)
            {
                sres[i] = MakeSolid(res[i]);
            }
            return sres;
        }
        /// <summary>
        /// Returns the difference of two solids as new solids: the second solid is removed from the first solid; the
        /// operands are not modified. If the solids are disjunct, a copy of the first solid is returned. If the second
        /// solid lies inside the first one without touching it, the result is the first solid with the second one as a
        /// cavity (a second entry of <see cref="Shells"/>). It is a cavity as well, if it touches the first one from
        /// inside only in a line or a point, like a cylinder lying or a sphere standing on the bottom of a box: such a
        /// contact cannot be told from a gap below the precision. (The older engine <see cref="BRepOperation"/> returns
        /// a copy of the first solid then.) If the second solid contains the first solid, an
        /// empty array is returned. Subtracting may split the first solid into
        /// several parts. Only the outer shell of each solid takes part in the operation, cavities (further entries of
        /// <see cref="Shells"/>) are ignored. The result has no layer or colour, use <see cref="Project.SetDefaults"/>
        /// or <see cref="IGeoObject.CopyAttributes"/> to set them.
        /// </summary>
        /// <param name="first">first solid</param>
        /// <param name="second">second solid, which is subtracted</param>
        /// <returns>the difference, one or more solids, or an empty array</returns>
        static public Solid[] Subtract(Solid first, Solid second)
        {
            if (UseBooleanOperation) return BooleanOperation.Subtract(first, second) ?? new Solid[0];
            // hier fehlt noch der Löcherkäse: Solids mit mehreren Shells
            BRepOperation bro = new BRepOperation(first.shells[0], second.shells[0], BRepOperation.Operation.difference);
            Shell[] res = bro.Result();
            Solid[] sres = new Solid[res.Length];
            for (int i = 0; i < res.Length; i++)
            {
                sres[i] = MakeSolid(res[i]);
            }
            Shell[] cavities = bro.Cavities;
            if (sres.Length == 1 && cavities.Length > 0) sres[0] = MakeSolid(res[0], cavities); // the second solid is a cavity
            if (sres.Length == 1 && bro.Unchanged) sres[0].flags |= Flags.unchanged;
            return sres;
        }
        /// <inheritdoc/>
        public override GeoObjectList Decompose()
        {
            Shell[] shells = this.Shells;
            GeoObjectList decomp = new GeoObjectList();
            for (int i = 0; i < shells.Length; ++i)
            {
                IGeoObject go = shells[i].Clone();
                go.CopyAttributes(this);
                decomp.Add(go);
            }
            return decomp;
        }
        internal void PreCalcTriangulation(double precisiton)
        {
            for (int i = 0; i < shells.Length; ++i)
            {
                shells[i].PreCalcTriangulation(precisiton);
            }
        }
        internal bool Simplify(double precision)
        {
            bool simplified = false;
            for (int i = 0; i < shells.Length; i++)
            {
                simplified |= shells[i].Simplify(precision);
            }
            return simplified;
        }
        /// <summary>
        /// Splits the solid by a plane and returns the parts on both sides as new solids; this solid is not modified.
        /// A plane that does not cut the solid (or only touches it) returns a single copy of it. Only the outer shell takes part,
        /// cavities are ignored.
        /// </summary>
        /// <param name="pln">the plane</param>
        /// <returns>the parts of the solid</returns>
        public Solid[] SplitByPlane(Plane pln)
        {
            // BooleanOperation, like Unite, Intersect and Subtract; it gives the same parts in the same order as BRepOperation,
            // which returned nothing or threw for a plane that does not cut the solid. The old engine stays selectable with
            // CADABILITY_BOOLEAN_ENGINE=BRepOperation.
            (Shell[] upper, Shell[] lower) = UseBooleanOperation ? BooleanOperation.SplitByPlane(Shells[0], pln) : BRepOperation.SplitByPlane(Shells[0], pln);
            List<Solid> res = new List<Solid>();
            foreach (Shell part in upper.Concat(lower))
            {
                Solid sld = Solid.Construct();
                sld.SetShell(part);
                res.Add(sld);
            }
            return res.ToArray();
        }
        /// <summary>
        /// Returns the points where the (infinite) line through <paramref name="location"/> with the given direction crosses
        /// the faces of this solid, in no particular order.
        /// </summary>
        /// <param name="location">a point on the line</param>
        /// <param name="direction">direction of the line</param>
        /// <returns>the intersection points, empty when the line misses the solid</returns>
        public GeoPoint[] GetLineIntersection(GeoPoint location, GeoVector direction)
        {
            List<GeoPoint> result = new List<GeoPoint>();
            for (int i = 0; i < shells.Length; i++)
            {
                result.AddRange(shells[i].GetLineIntersection(location, direction));
            }
            return result.ToArray();
        }
        internal bool ShowFeatureAxis
        {
            get
            {
                if (Shells.Length == 0) return false;
                return Shells[0].ShowFeatureAxis;
            }
            set
            {
                using (new ChangingAttribute(this, "ShowFeatureAxis", !value))
                {
                    for (int i = 0; i < Shells.Length; i++)
                    {
                        Shells[i].ShowFeatureAxis = value;
                    }
                }
            }
        }

        #region ISerializable Members
        /// <summary>
        /// Constructor required by deserialization
        /// </summary>
        /// <param name="info">SerializationInfo</param>
        /// <param name="context">StreamingContext</param>
        protected Solid(SerializationInfo info, StreamingContext context)
            : base(context)
        {
            SerializationInfoEnumerator e = info.GetEnumerator();
            while (e.MoveNext())
            {
                switch (e.Name)
                {   // um Exceptions zu verhindern und Def bzw. Colordef gleichermaßen zu lesen
                    default:
                        base.SetSerializationValue(e.Name, e.Value);
                        break;
                    case "Shells":
                        shells = e.Value as Shell[];
                        break;
                    case "Def": // hieß früher dummerweise "Def"
                    case "ColorDef":
                        colorDef = e.Value as ColorDef;
                        break;
                    case "Name":
                        name = e.Value as string;
                        break;
                }
            }
            //shells = info.GetValue("Shells", typeof(Shell[])) as Shell[];
            //colorDef = ColorDef.Read(info, context);
            //if (colorDef == null)
            //{
            //    colorDef = ColorDef.Read("Def", info, context);
            //}
            //try
            //{
            //    name = info.GetString("Name");
            //}
            //catch (SerializationException)
            //{
            //    name = null;
            //}
        }
        void ISerializable.GetObjectData(SerializationInfo info, StreamingContext context)
        {
            base.GetObjectData(info, context);
            info.AddValue("Shells", shells, typeof(Shell[]));
            info.AddValue("ColorDef", colorDef);
            info.AddValue("Name", name);
        }
        /// <inheritdoc/>
        public override void SetObjectData(IJsonReadData data)
        {
            base.SetObjectData(data);
            shells = data.GetProperty<Shell[]>("Shells");
            colorDef = data.GetPropertyOrDefault<ColorDef>("ColorDef");
            name = data.GetPropertyOrDefault<string>("Name");
            flags = data.GetPropertyOrDefault<Flags>("Flags");
            data.RegisterForSerializationDoneCallback(this);
        }
        /// <inheritdoc/>
        public override void GetObjectData(IJsonWriteData data)
        {
            base.GetObjectData(data);
            data.AddProperty("Shells", shells);
            data.AddProperty("ColorDef", colorDef);
            data.AddProperty("Name", name);
            data.AddProperty("Flags", flags);
        }
        #endregion
        #region IDeserializationCallback Members
        void IDeserializationCallback.OnDeserialization(object sender)
        {
            for (int i = 0; i < shells.Length; ++i)
            {
                shells[i].Owner = this;
                shells[i].Layer = this.Layer;
                shells[i].WillChangeEvent += new ChangeDelegate(OnWillChange);
                shells[i].DidChangeEvent += new ChangeDelegate(OnDidChange);
            }
            if (Constructed != null) Constructed(this);
        }
        void IJsonSerializeDone.SerializationDone(JsonSerialize jsonSerialize)
        {
            for (int i = 0; i < shells.Length; ++i)
            {
                shells[i].Owner = this;
                shells[i].Layer = this.Layer;
                shells[i].WillChangeEvent += new ChangeDelegate(OnWillChange);
                shells[i].DidChangeEvent += new ChangeDelegate(OnDidChange);
            }
            if (Constructed != null) Constructed(this);
        }
        #endregion
        #region IColorDef Members
        private ColorDef colorDef;
        /// <summary>
        /// The color of this solid. Setting it sets the same color on all shells of the solid (and hence on their faces);
        /// the change is undoable and raises the change events.
        /// </summary>
        public ColorDef ColorDef
        {
            get => colorDef;
            set
            {
                using (ChangingAttribute.Create(this, colorDef))
                {
                    colorDef = ColorDefForOwner(value);
                    if (shells != null)
                    {
                        for (int i = 0; i < shells.Length; ++i)
                        {
                            shells[i].ColorDef = colorDef;
                        }
                    }
                }
            }
        }
        void IColorDef.SetTopLevel(ColorDef newValue)
        {
            colorDef = newValue;
        }
        void IColorDef.SetTopLevel(ColorDef newValue, bool overwriteChildNullColor)
        {
            colorDef = newValue;
            if (overwriteChildNullColor)
            {
                if (shells != null)
                {
                    for (int i = 0; i < shells.Length; ++i)
                    {
                        if (shells[i].ColorDef == null) (shells[i] as IColorDef).SetTopLevel(newValue, true);
                    }
                }
            }
        }
        #endregion
        #region IGetSubShapes Members
        IGeoObject IGetSubShapes.GetEdge(int[] id, int index)
        {
            for (int i = 0; i < shells.Length; ++i)
            {
                if (shells[i].UniqueId == id[index])
                    return (shells[i] as IGetSubShapes).GetEdge(id, index + 1);
            }
            return null; // sollte nicht vorkommen
        }
        IGeoObject IGetSubShapes.GetFace(int[] id, int index)
        {
            for (int i = 0; i < shells.Length; ++i)
            {
                if (shells[i].UniqueId == id[index])
                    return (shells[i] as IGetSubShapes).GetFace(id, index + 1);
            }
            return null; // sollte nicht vorkommen
        }
        #endregion
        #region IGeoObjectOwner Members
        void IGeoObjectOwner.Remove(IGeoObject toRemove)
        {
            if (toRemove is Shell shell && shell == Shells[0])
            {
                using (new Changing(this, "SetShell", Shells[0]))
                {
                    shells = new Shell[0];
                }
            }
        }
        void IGeoObjectOwner.Add(IGeoObject toAdd)
        {
            if (toAdd is Shell shell)
            {
                using (new Changing(this, "RemoveShell", shell))
                {
                    if (Shells == null || Shells.Length == 0) shells = new Shell[1];
                    Shells[0] = shell;
                    shell.Owner = this;
                }
            }
        }
        #endregion

        internal void AssertOutwardOrientation()
        {
            shells[0].AssertOutwardOrientation(); // there must be at least one Shell (and in most cases this is the only one)
            for (int i = 1; i < shells.Length; ++i)
            {   // all inner Shells are reverse oriented, i.e. the (normals of the) faces point away from the solid, into the inner part of the holes
                shells[i].AssertOutwardOrientation();
                shells[i].ReverseOrientation();
            }
            flags |= Flags.oriented;
        }

        int IExportStep.Export(ExportStep export, bool topLevel)
        {   // MANIFOLD_SOLID_BREP and BREP_WITH_VOIDS are Geometric_Representation_Items
            if (string.IsNullOrEmpty(shells[0].Name)) shells[0].Name = NameOrEmpty;
            // the cavities are either additional connected components of the first shell or additional shells (#416)
            (HashSet<Face> hull, HashSet<Face>[] holes) = shells[0].GetHullAndHoles();
            List<IEnumerable<Face>> voids = new List<IEnumerable<Face>>(holes);
            for (int i = 1; i < shells.Length; i++) voids.Add(shells[i].Faces);
            int msb;
            if (voids.Count == 0)
            {
                int shellnr = (shells[0] as IExportStep).Export(export, false);
                msb = export.WriteDefinition("MANIFOLD_SOLID_BREP(" + ExportStep.StepString(NameOrEmpty) + ",#" + shellnr.ToString() + ")");
            }
            else
            {   // #10=BREP_WITH_VOIDS('name',#11,(#12));
                // #12=ORIENTED_CLOSED_SHELL('',*,#13,.F.);
                // The normals of a CLOSED_SHELL point out of the enclosed volume, the normals of a void shell therefore point into
                // the material, and the orientation .F. reverses them. In CADability the normals of a cavity point into the cavity,
                // so the faces of a cavity are written reversed.
                int outer = shells[0].ExportClosedShell(export, hull, shells[0].NameOrEmpty);
                StringBuilder voidList = new StringBuilder();
                foreach (IEnumerable<Face> cavity in voids)
                {
                    List<Face> reversed = Shell.ClonePart(cavity);
                    foreach (Face fc in reversed) fc.ReverseOrientation();
                    int cs = shells[0].ExportClosedShell(export, reversed, "");
                    int ocs = export.WriteDefinition("ORIENTED_CLOSED_SHELL('',*,#" + cs.ToString() + ",.F.)");
                    if (voidList.Length > 0) voidList.Append(",");
                    voidList.Append("#" + ocs.ToString());
                }
                msb = export.WriteDefinition("BREP_WITH_VOIDS(" + ExportStep.StepString(NameOrEmpty) + ",#" + outer.ToString() + ",(" + voidList.ToString() + "))");
            }
            if (colorDef != null)
            {
                colorDef.MakeStepStyle(msb, export);
            }
            //#731 = PRODUCT( 'A0501_SASIL_plus_00_50_185_3_polig', 'A0501_SASIL_plus_00_50_185_3_polig', 'PART-A0501_SASIL_plus_00_50_185_3_polig-DESC', ( #2 ) );
            //#1442 = PRODUCT_DEFINITION_FORMATION_WITH_SPECIFIED_SOURCE( ' ', 'NONE', #731, .NOT_KNOWN. );
            //#732 = PRODUCT_DEFINITION( 'NONE', 'NONE', #1442, #3 );
            //#253 = PRODUCT_DEFINITION_SHAPE( 'NONE', 'NONE', #732 );
            //#254 = ADVANCED_BREP_SHAPE_REPRESENTATION( 'A0501_SASIL_plus_00_50_185_3_polig', ( #733 ), #4 );
            //#9 = SHAPE_DEFINITION_REPRESENTATION( #253, #254 );
            int product = export.WriteDefinition("PRODUCT( " + ExportStep.StepString(NameOrEmpty) + "," + ExportStep.StepString(NameOrEmpty) + ",'',(#2))");
            int pdf = export.WriteDefinition("PRODUCT_DEFINITION_FORMATION_WITH_SPECIFIED_SOURCE( ' ', 'NONE', #" + product.ToString() + ", .NOT_KNOWN. )");
            int pd = export.WriteDefinition("PRODUCT_DEFINITION( 'NONE', 'NONE', #" + pdf.ToString() + ", #3 )");
            int pds = export.WriteDefinition("PRODUCT_DEFINITION_SHAPE( 'NONE', 'NONE', #" + pd.ToString() + " )");
            int brep = export.WriteDefinition("ADVANCED_BREP_SHAPE_REPRESENTATION(" + ExportStep.StepString(NameOrEmpty) + ", ( #" + msb.ToString() + "), #4 )");
            export.WriteDefinition("SHAPE_DEFINITION_REPRESENTATION( #" + pds.ToString() + ", #" + brep.ToString() + ")");
            return brep;
        }

        private class BRepOpAction : ConstructAction
        {
            private Solid solid;

            public BRepOpAction(Solid solid)
            {
                this.solid = solid;
            }
            public override string GetID()
            {
                throw new NotImplementedException();
            }
            public override void OnSetAction()
            {
                base.OnSetAction();
            }

            public override bool OnCommand(string MenuId)
            {
                return base.OnCommand(MenuId);
            }
            public override bool OnUpdateCommand(string MenuId, CommandState CommandState)
            {
                return base.OnUpdateCommand(MenuId, CommandState);
            }
        }

        /// <summary>
        /// Returns true when the other solid has the same shells, faces and edges with the same geometry (within
        /// <see cref="Precision.eps"/>) as this solid. Attributes like layer and colour are not compared.
        /// </summary>
        /// <param name="other">the solid to compare with</param>
        /// <returns>true when the geometry is the same</returns>
        public bool SameGeometry(Solid other)
        {
            if (this.Shells.Length != other.Shells.Length) return false;
            for (int i = 0; i < this.Shells.Length; i++)
            {
                if (!Shells[i].SameGeometry(other.Shells[i])) return false;
            }
            return true;
        }

        /// <summary>
        /// Returns a menu, which is shown when there is a right click on the solid
        /// </summary>
        /// <param name="frame"></param>
        /// <returns></returns>
        internal MenuWithHandler[] GetContextMenu(IFrame frame)
        {
            List<MenuWithHandler> res = new List<MenuWithHandler>();
            Model owner = this.Owner as Model;
            if (owner != null)
            {
                GeoObjectList fromBox = owner.GetObjectsFromBox(this.GetExtent(0.0));
                List<Solid> otherSolids = new List<Solid>();
                for (int i = 0; i < fromBox.Count; i++)
                {
                    if (fromBox[i] is Solid sld && sld != this) otherSolids.Add(sld);
                }
                if (otherSolids.Count > 0)
                {   // there are other solids close to this solid, it is not guaranteed that these other solids interfere with this solid
                    MenuWithHandler mhSubtractFrom = new MenuWithHandler();
                    mhSubtractFrom.ID = "MenuId.Solid.RemoveFrom";
                    mhSubtractFrom.Text = StringTable.GetString("MenuId.Solid.RemoveFrom", StringTable.Category.label);
                    mhSubtractFrom.Target = new BRepOpAction(this);
                    res.Add(mhSubtractFrom);
                    MenuWithHandler mhSubtractFromAll = new MenuWithHandler();
                    mhSubtractFromAll.ID = "MenuId.Solid.RemoveFromAll";
                    mhSubtractFromAll.Text = StringTable.GetString("MenuId.Solid.RemoveFromAll", StringTable.Category.label);
                    mhSubtractFromAll.Target = new BRepOpWith(this, otherSolids, frame);
                    res.Add(mhSubtractFromAll);
                    MenuWithHandler mhSubtractAllFromThis = new MenuWithHandler();
                    mhSubtractAllFromThis.ID = "MenuId.Solid.RemoveAll";
                    mhSubtractAllFromThis.Text = StringTable.GetString("MenuId.Solid.RemoveAll", StringTable.Category.label);
                    mhSubtractAllFromThis.Target = new BRepOpWith(this, otherSolids, frame);
                    res.Add(mhSubtractAllFromThis);
                    MenuWithHandler mhUniteWith = new MenuWithHandler();
                    mhUniteWith.ID = "MenuId.Solid.UniteWith";
                    mhUniteWith.Text = StringTable.GetString("MenuId.Solid.UniteWith", StringTable.Category.label);
                    mhUniteWith.Target = new BRepOpAction(this);
                    res.Add(mhUniteWith);
                    MenuWithHandler mhUniteWithAll = new MenuWithHandler();
                    mhUniteWithAll.ID = "MenuId.Solid.UniteWithAll";
                    mhUniteWithAll.Text = StringTable.GetString("MenuId.Solid.UniteWithAll", StringTable.Category.label);
                    mhUniteWithAll.Target = new BRepOpWith(this, otherSolids, frame);
                    res.Add(mhUniteWithAll);
                    MenuWithHandler mhIntersectWith = new MenuWithHandler();
                    mhIntersectWith.ID = "MenuId.Solid.IntersectWith";
                    mhIntersectWith.Text = StringTable.GetString("MenuId.Solid.IntersectWith", StringTable.Category.label);
                    mhIntersectWith.Target = new BRepOpAction(this);
                    res.Add(mhIntersectWith);
                    MenuWithHandler mhSplitWith = new MenuWithHandler();
                    mhSplitWith.ID = "MenuId.Solid.SplitWith";
                    mhSplitWith.Text = StringTable.GetString("MenuId.Solid.SplitWith", StringTable.Category.label);
                    mhSplitWith.Target = new BRepOpAction(this);
                    res.Add(mhSplitWith);
                    MenuWithHandler mhSplitWithAll = new MenuWithHandler();
                    mhSplitWithAll.ID = "MenuId.Solid.SplitWithAll";
                    mhSplitWithAll.Text = StringTable.GetString("MenuId.Solid.SplitWithAll", StringTable.Category.label);
                    mhSplitWithAll.Target = new BRepOpWith(this, otherSolids, frame);
                    res.Add(mhSplitWithAll);
                }
            }
            MenuWithHandler mhtr = new MenuWithHandler();
            if (this.Layer != null && this.Layer.Name == "CADability.Transparent")
            {
                mhtr.ID = "MenuId.MakeOpaque";
                mhtr.Text = StringTable.GetString("MenuId.MakeOpaque", StringTable.Category.label);
                mhtr.Target = SimpleMenuCommand.HandleCommand((menuId) =>
                {   // reset the layer of this solid
                    Layer layer = UserData.GetData("CADability.OriginalLayer") as Layer;
                    if (layer != null)
                    {
                        Layer = layer;
                        UserData.RemoveUserData("CADability.OriginalLayer");
                    }
                    else
                    {
                        Style sldstl = frame.Project.StyleList.GetDefault(Style.EDefaultFor.Solids);
                        if (sldstl != null && sldstl.Layer != null) Layer = sldstl.Layer;
                    }
                    return true;
                });
                res.Add(mhtr);
            }
            else
            {
                mhtr.ID = "MenuId.MakeTransparent";
                mhtr.Text = StringTable.GetString("MenuId.MakeTransparent", StringTable.Category.label);
                mhtr.Target = SimpleMenuCommand.HandleCommand((menuId) =>
                {   // reset the layer of this solid
                    UserData.Add("CADability.OriginalLayer", Layer);
                    Layer layer = frame.Project.LayerList.CreateOrFind("CADability.Transparent");
                    layer.Transparency = 128; // should be configurable
                    Layer = layer;
                    return true;
                });
                res.Add(mhtr);
            }
            MenuWithHandler mhhide = new MenuWithHandler();
            mhhide.ID = "MenuId.Solid.Hide"; // hide this solid
            mhhide.Text = StringTable.GetString("MenuId.Solid.Hide", StringTable.Category.label);
            mhhide.Target = SimpleMenuCommand.HandleCommand((menuId) =>
            {
                if (!UserData.ContainsData("CADability.OriginalLayer"))
                {
                    if (Layer == null)
                    {
                        Style sldstl = frame.Project.StyleList.GetDefault(Style.EDefaultFor.Solids);
                        if (sldstl != null && sldstl.Layer != null) Layer = sldstl.Layer;
                    }
                    UserData.Add("CADability.OriginalLayer", Layer);
                }
                Layer layer = frame.Project.LayerList.CreateOrFind("CADability.Hidden");
                Layer = layer;
                if (frame.ActiveView is ModelView mv) mv.SetLayerVisibility(layer, false);
                return true;
            });
            res.Add(mhhide);
            MenuWithHandler mhsel = new MenuWithHandler();
            mhsel.ID = "MenuId.Selection.Set";
            mhsel.Text = StringTable.GetString("MenuId.Selection.Set", StringTable.Category.label);
            mhsel.Target = new SetSelection(this, frame.ActiveAction as SelectObjectsAction);
            res.Add(mhsel);
            MenuWithHandler mhadd = new MenuWithHandler();
            mhadd.ID = "MenuId.Selection.Add";
            mhadd.Text = StringTable.GetString("MenuId.Selection.Add", StringTable.Category.label);
            mhadd.Target = new SetSelection(this, frame.ActiveAction as SelectObjectsAction);
            res.Add(mhadd);
            MenuWithHandler mhremove = new MenuWithHandler();
            mhremove.ID = "MenuId.Remove";
            mhremove.Text = StringTable.GetString("MenuId.Remove", StringTable.Category.label);
            mhremove.Target = SimpleMenuCommand.HandleCommand((menuId) =>
            {
                Model model = Owner as Model;
                if (model != null) model.Remove(this);
                return true;
            });
            res.Add(mhremove);
            return res.ToArray();
        }

        public Face FindFace(GeoPoint point3dOnFace)
        {
            var res = Shells[0].Faces.MinBy(f => Math.Abs(f.Distance(point3dOnFace)));
            return res;
        }
    }
    /// <summary>
    /// Command handler for the entries of the context menu of a <see cref="Solid"/> that apply a boolean operation to the
    /// solid and all other solids whose extent overlaps it: "MenuId.Solid.RemoveFromAll" subtracts the solid from the
    /// others, "MenuId.Solid.RemoveAll" subtracts the others from the solid, "MenuId.Solid.UniteWithAll" unites them all,
    /// "MenuId.Solid.IntersectWithAll" keeps the common part and "MenuId.Solid.SplitWithAll" splits the solids into the
    /// fragments made by their mutual intersections. The results replace the original solids in their owner (model or
    /// block) within a single undo frame. Created by the solid when its context menu is built.
    /// </summary>
    [Obsolete("Removed in CADability 2.0: it belonged to a context menu that was never shown. Use Solid.Unite, Intersect, Subtract or SplitByPlane.")]
    public class BRepOpWith : ICommandHandler
    {
        private Solid solid;
        private List<Solid> other;
        private IFrame frame;
        /// <summary>
        /// Creates the handler for <paramref name="solid"/> and the solids <paramref name="other"/> it interacts with.
        /// </summary>
        /// <param name="solid">the solid whose context menu is shown</param>
        /// <param name="other">the other solids, those whose extent overlaps the extent of <paramref name="solid"/></param>
        /// <param name="frame">the frame, whose project provides the undo frame</param>
        public BRepOpWith(Solid solid, List<Solid> other, IFrame frame)
        {
            this.solid = solid;
            this.other = other;
            this.frame = frame;
        }

        bool ICommandHandler.OnCommand(string MenuId)
        {
            // make a collision detection of the solid with the other solids here. Maybe this object was constructed without ever beeing used as a command target
            // so the collision detection in the constructor would be unnecessary.
            // Collision detection is not reliable when the two solid only share a common face, i.e. we want to glue it together
            //for (int i = other.Count-1; i >=0; --i)
            //{
            //    CollisionDetection cd = new CollisionDetection(solid.Shells[0], other[i].Shells[0]);
            //    if (!cd.GetResult(Precision.eps, out _)) other.RemoveAt(i);
            //}

            switch (MenuId)
            {
                case "MenuId.Solid.RemoveFromAll":
                    using (frame.Project.Undo.UndoFrame)
                    {
                        foreach (Solid sld in other)
                        {
                            Solid[] res = Solid.Subtract(sld, solid);
                            if (res != null)
                            {
                                if (res.Length != 1 || !res[0].flags.HasFlag(Solid.Flags.unchanged))
                                {
                                    IGeoObjectOwner owner = sld.Owner;
                                    owner.Remove(sld);
                                    for (int i = 0; i < res.Length; i++)
                                    {
                                        owner.Add(res[i]);
                                    }
                                }
                            }
                        }
                        solid.Owner.Remove(solid);
                    }
                    break;
                case "MenuId.Solid.UniteWithAll":
                    {
                        using (frame.Project.Undo.UndoFrame)
                        {
                            Solid accumulate = solid;
                            int count = 0;
                            foreach (Solid sld in other)
                            {
                                Solid tmp = Solid.Unite(sld, accumulate);
                                if (tmp != null)
                                {
                                    accumulate = tmp;
                                    count++;
                                    sld.Owner.Remove(sld);
                                }
                            }
                            IGeoObjectOwner owner = solid.Owner;
                            if (owner != null)
                            {
                                owner.Remove(solid);
                                owner.Add(accumulate);
                            }
                        }
                        // if (frame != null) frame.UIService.ShowMessageBox(StringTable.GetString("Menu.NotImplemented", StringTable.Category.label), StringTable.GetString("Error"), MessageBoxButtons.OK);
                    }
                    break;
                case "MenuId.Solid.RemoveAll":
                    using (frame.Project.Undo.UndoFrame)
                    {
                        List<Solid> fragments = new List<Solid>();
                        fragments.Add(solid);
                        foreach (Solid sld in other)
                        {
                            List<Solid> newfragments = new List<Solid>();
                            for (int i = 0; i < fragments.Count; i++)
                            {
                                Solid[] res = Solid.Subtract(fragments[i], sld);
                                if (res != null && res.Length > 0)
                                {
                                    newfragments.AddRange(res);
                                }
                                else
                                {
                                    newfragments.Add(fragments[i]);
                                }
                            }
                            fragments = newfragments;
                        }
                        IGeoObjectOwner owner = solid.Owner;
                        owner.Remove(solid);
                        foreach (Solid sld in other)
                        {
                            owner.Remove(sld);
                        }
                        for (int i = 0; i < fragments.Count; i++)
                        {
                            owner.Add(fragments[i]);
                        }
                    }
                    break;
                case "MenuId.Solid.SplitWithAll":
                    {
                        List<Solid> fragments = new List<Solid>();
                        fragments.Add(solid);
                        foreach (Solid sld in other)
                        {
                            List<Solid> newfragments = new List<Solid>();
                            for (int i = 0; i < fragments.Count; i++)
                            {
                                Solid[] res1 = Solid.Subtract(fragments[i], sld);
                                Solid[] res2 = Solid.Subtract(sld, fragments[i]);
                                Solid[] res3 = Solid.Intersect(fragments[i], sld);
                                if (res1 != null && res1.Length > 0)
                                {
                                    if (res1 != null) newfragments.AddRange(res1);
                                    if (res2 != null) newfragments.AddRange(res2);
                                    if (res3 != null) newfragments.AddRange(res3);
                                }
                                else
                                {
                                    newfragments.Add(fragments[i]);
                                }
                            }
                            fragments = newfragments;
                        }
                        IGeoObjectOwner owner = solid.Owner;
                        owner.Remove(solid);
                        foreach (Solid sld in other)
                        {
                            owner.Remove(sld);
                        }
                        for (int i = 0; i < fragments.Count; i++)
                        {
                            owner.Add(fragments[i]);
                        }
                    }
                    break;
                case "MenuId.Solid.IntersectWithAll":
                    {
                        List<Solid> fragments = new List<Solid>();
                        fragments.Add(solid);
                        foreach (Solid sld in other)
                        {
                            List<Solid> newfragments = new List<Solid>();
                            for (int i = 0; i < fragments.Count; i++)
                            {
                                Solid[] res = Solid.Intersect(fragments[i], sld);
                                if (res != null && res.Length > 0)
                                {
                                    newfragments.AddRange(res);
                                }
                                else
                                {
                                    newfragments.Add(fragments[i]);
                                }
                            }
                            fragments = newfragments;
                        }
                        IGeoObjectOwner owner = solid.Owner;
                        owner.Remove(solid);
                        foreach (Solid sld in other)
                        {
                            owner.Remove(sld);
                        }
                        for (int i = 0; i < fragments.Count; i++)
                        {
                            owner.Add(fragments[i]);
                        }
                    }
                    break;
                default:
                    frame.UIService.ShowMessageBox(StringTable.GetString("Menu.NotImplemented", StringTable.Category.label), StringTable.GetString("Error"), MessageBoxButtons.OK);
                    break;
            }
            return false;
        }

        void ICommandHandler.OnSelected(MenuWithHandler selectedMenu, bool selected)
        {
        }

        bool ICommandHandler.OnUpdateCommand(string MenuId, CommandState CommandState)
        {
            return true;
        }
    }
}
