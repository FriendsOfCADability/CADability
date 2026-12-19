using System;
using System.Collections;
using System.Reflection;
using System.Runtime.Serialization;
using CADability.UserInterface;


namespace CADability.GeoObject
{
    using System.Collections.Generic;
    using System.Globalization;
    using System.Runtime.CompilerServices;
    using CADability.Actions;
    using CADability.Attribute;

    /// <summary>
    /// Delegate method that is invoked when a GeoObject is about to change or did change.
    /// </summary>
    /// <param name="Sender">The GeoObject</param>
    /// <param name="Change">Type of change</param>
    public delegate void ChangeDelegate(IGeoObject Sender, GeoObjectChange Change);


    /// <summary>
    /// Receives the objects of a <see cref="Model"/> sorted into the display lists that the renderer paints one after
    /// the other: <see cref="IGeoObject.PaintTo3DList"/> of each object calls <see cref="Add"/> to say which lists the
    /// object belongs to. The lists are kept per <see cref="Layer"/>, so that visibility and transparency of a layer can
    /// be applied to all of its objects at once. Implemented by <see cref="Model"/>; not intended to be implemented by
    /// user code.
    /// </summary>
    public interface ICategorizedDisplayLists
    {
        /// <summary>
        /// Adds <paramref name="go"/> to the display lists of <paramref name="layer"/>. With <paramref name="addToFace"/>
        /// the object is painted together with the faces (opaque surfaces, painted first), with <paramref name="addToLinear"/>
        /// together with the curves (painted after the faces, so they are not hidden by faces they lie on); both flags may be
        /// set for an object that has faces and edges. With neither flag the object goes to the list of transparent objects,
        /// which is painted last. An <see cref="UnscaledGeoObject"/> is always collected in a list of its own, regardless of
        /// the flags.
        /// </summary>
        /// <param name="layer">the layer whose lists receive the object; null for objects without a layer</param>
        /// <param name="addToFace">true to paint the object together with the faces</param>
        /// <param name="addToLinear">true to paint the object together with the curves</param>
        /// <param name="go">the object to add</param>
        void Add(Layer layer, bool addToFace, bool addToLinear, IGeoObject go);
    }
    internal struct DelayedDisplayObject
    {
        public ModOp modOp;
        public IGeoObject geoObject;
        public DelayedDisplayObject(ModOp modOp, IGeoObject geoObject)
        {
            this.modOp = modOp;
            this.geoObject = geoObject;
        }
    }
    internal class LayerToDisplayListDictionary : Dictionary<Layer, IPaintTo3DList>
    {
        public new void Clear()
        {
            foreach (KeyValuePair<Layer, IPaintTo3DList> item in this)
            {
                if (item.Value != null) item.Value.Dispose();
            }
            base.Clear();
        }
    }
    internal class CategorizedDisplayLists : ICategorizedDisplayLists
    {
        internal LayerToDisplayListDictionary layerFaceDisplayList; // Alle Faces, geordnet nach Layern
        internal LayerToDisplayListDictionary layerCurveDisplayList; // alle Curves etc. geordnet nach Layern
        internal LayerToDisplayListDictionary layerTransparentDisplayList; // Alle transparenten, geordnet nach Layern
        internal Dictionary<Layer, GeoObjectList> layerUnscaledObjects; // die Liste aller UnscaledObjects
        internal Dictionary<Layer, List<IGeoObject>> layerFaceObjects; // temporär Alle Faces, geordnet nach Layern
        internal Dictionary<Layer, List<IGeoObject>> layerCurveObjects; // temporär alle Curves etc. geordnet nach Layern
        internal Dictionary<Layer, List<IGeoObject>> layerTransparentObjects; // temporär Alle transparenten, geordnet nach Layern
        public Layer NullLayer;
        public CategorizedDisplayLists()
        {
            layerFaceDisplayList = new LayerToDisplayListDictionary();
            layerCurveDisplayList = new LayerToDisplayListDictionary();
            layerTransparentDisplayList = new LayerToDisplayListDictionary();
            layerUnscaledObjects = new Dictionary<Layer, GeoObjectList>();
            layerFaceObjects = new Dictionary<Layer, List<IGeoObject>>();
            layerCurveObjects = new Dictionary<Layer, List<IGeoObject>>();
            layerTransparentObjects = new Dictionary<Layer, List<IGeoObject>>();
            NullLayer = new Layer("NullLayer");
        }

        public void Finish(IPaintTo3D paintTo3D)
        {
            layerFaceDisplayList.Clear();
            layerCurveDisplayList.Clear();
            layerTransparentDisplayList.Clear();
            paintTo3D.PaintFaces(PaintTo3D.PaintMode.FacesOnly);
            foreach (KeyValuePair<Layer, List<IGeoObject>> kv in layerFaceObjects)
            {
                paintTo3D.OpenList("layerFaceObjects");
                foreach (IGeoObject go in kv.Value)
                {
                    go.PaintTo3D(paintTo3D);
                }
                layerFaceDisplayList[kv.Key] = paintTo3D.CloseList();
            }
            foreach (KeyValuePair<Layer, List<IGeoObject>> kv in layerTransparentObjects)
            {
                paintTo3D.OpenList("layerTransparentObjects");
                foreach (IGeoObject go in kv.Value)
                {
                    go.PaintTo3D(paintTo3D);
                }
                layerTransparentDisplayList[kv.Key] = paintTo3D.CloseList();
            }
            paintTo3D.PaintFaces(PaintTo3D.PaintMode.CurvesOnly);
            foreach (KeyValuePair<Layer, List<IGeoObject>> kv in layerCurveObjects)
            {
                paintTo3D.OpenList("layerCurveObjects");
                foreach (IGeoObject go in kv.Value)
                {
                    go.PaintTo3D(paintTo3D);
                }
                layerCurveDisplayList[kv.Key] = paintTo3D.CloseList();
            }
            layerFaceObjects.Clear();
            layerCurveObjects.Clear();
            layerTransparentObjects.Clear();
        }
        #region ICategorizedDisplayLists Members
        void ICategorizedDisplayLists.Add(Layer layer, bool addToFace, bool addToLinear, IGeoObject go)
        {
            if (layer == null) layer = NullLayer;
            if (go is UnscaledGeoObject)
            {
                GeoObjectList list;
                if (!layerUnscaledObjects.TryGetValue(layer, out list))
                {
                    list = new GeoObjectList();
                    layerUnscaledObjects[layer] = list;
                }
                list.Add(go);
                return; // nicht weiter verarbeiten
            }
            if (addToFace)
            {
                List<IGeoObject> list;
                if (!layerFaceObjects.TryGetValue(layer, out list))
                {
                    list = new List<IGeoObject>();
                    layerFaceObjects[layer] = list;
                }
                list.Add(go);
            }
            if (addToLinear)
            {
                List<IGeoObject> list;
                if (!layerCurveObjects.TryGetValue(layer, out list))
                {
                    list = new List<IGeoObject>();
                    layerCurveObjects[layer] = list;
                }
                list.Add(go);
            }
            if (!addToFace && !addToLinear)
            {
                List<IGeoObject> list;
                if (!layerTransparentObjects.TryGetValue(layer, out list))
                {
                    list = new List<IGeoObject>();
                    layerTransparentObjects[layer] = list;
                }
                list.Add(go);
            }
        }
        #endregion
    }

    /// <summary>
    /// An <see cref="IGeoObject"/> object is either owned by a <see cref="Model"/>
    /// or by a <see cref="Block"/> or it has no owner. The property <see cref="IGeoObject.Owner"/>
    /// sets or gets that owner. The <see cref="Model"/> or <see cref="Block"/> implement this
    /// interface. If you need more functionality than Add and Remove, try to cast
    /// IGeoObjectOwner to Model or Block.
    /// </summary>

    public interface IGeoObjectOwner
    {
        /// <summary>
        /// Removes the given <see cref="IGeoObject"/> from this container.
        /// </summary>
        /// <param name="toRemove">IGeoObject to remove</param>
        void Remove(IGeoObject toRemove);
        /// <summary>
        /// Adds the given <see cref="IGeoObject"/> to this container.
        /// </summary>
        /// <param name="toAdd"></param>
        void Add(IGeoObject toAdd);
    }

    /// <summary>
    /// Flags that say which attributes an object takes from the <see cref="Block"/> it belongs to ("by block") instead
    /// of carrying a value of its own. The values can be combined. Currently not evaluated by CADability: a color that
    /// comes from the block is expressed by a <see cref="ColorDef"/> with <see cref="ColorDef.ColorSource.fromParent"/>.
    /// </summary>
    public enum AttributeUsage
    {
        /// <summary>
        /// The color is taken from the block.
        /// </summary>
        ColorByBlock = 0x01,
        /// <summary>
        /// The layer is taken from the block.
        /// </summary>
        LayerByBlock = 0x02,
        /// <summary>
        /// The line pattern is taken from the block.
        /// </summary>
        LinePatternByBlock = 0x04,
        /// <summary>
        /// The line width is taken from the block.
        /// </summary>
        LineWidthByBlock = 0x08
    }

    /// <summary>
    /// Selects how precisely <see cref="IGeoObject.GetExtent(Projection, ExtentPrecision)"/> and
    /// <see cref="IGeoObject.GetQuadTreeItem"/> compute the 2d extent of an object.
    /// </summary>
    public enum ExtentPrecision
    {
        /// <summary>
        /// A quick estimate that may be larger than the real extent, e.g. the projection of the 3d bounding box
        /// or of the control points. Sufficient for display lists, quad trees and similar purposes.
        /// </summary>
        Raw,
        /// <summary>
        /// The exact extent of the projected object.
        /// </summary>
        Exact
    }


    /// <summary>
    /// An item of a 2d <see cref="QuadTree"/> of projected objects that also knows its depth: in addition to the 2d extent
    /// and the hit test of <see cref="IQuadTreeInsertable"/> it tells how far in front of the viewer the object is at a
    /// given 2d point, which decides which of several objects under the cursor is in front and gets picked.
    /// <see cref="IGeoObject.GetQuadTreeItem"/> returns such an item; composite objects return a
    /// <see cref="QuadTreeCollection"/> of the items of their parts.
    /// </summary>
    public interface IQuadTreeInsertableZ : IQuadTreeInsertable
    {
        /// <summary>
        /// Returns the depth of the object at the 2d point <paramref name="p"/> of the projection: the z coordinate in the
        /// coordinate system of the projection, larger values being closer to the viewer. For a collection of items it is
        /// the maximum over the parts; where the object does not cover the point the value is not meaningful.
        /// </summary>
        /// <param name="p">the point in the 2d coordinates of the projection</param>
        /// <returns>the z position of the object at that point</returns>
        double GetZPosition(GeoPoint2D p);
    }

    /// <summary>
    /// IGeoObject is the interface that all geometric entities must support.
    /// </summary>
    /// <remarks>
    /// Implement this interface only by deriving from <see cref="IGeoObjectImpl"/>. Members may be added to it in a minor release; the base
    /// class then provides them, so that classes derived from it keep working.
    /// </remarks>

    public interface IGeoObject : ILayer, IStyle, IOctTreeInsertable, IComparable
    {
        /// <summary>
        /// Modifies this GeoObject with the given <see cref="ModOp">modification operation</see>
        /// (includes moving, rotating, reflecting, scaling etc.).
        /// </summary>
        /// <param name="m">Operation to be applied</param>
        void Modify(ModOp m);
        /// <summary>
        /// Clones this GeoObject.
        /// </summary>
        /// <returns>the cloned GeoObject</returns>
        IGeoObject Clone();
        /// <summary>
        /// Determins whether this GeoObject has child objects. E.g. <see cref="Block"/> objects have children.
        /// This is necessary when the child objects have different Layers
        /// </summary>
        /// <returns></returns>
        bool HasChildren();
        /// <summary>
        /// Returns the number of children the GeoObject has. Simple GeoObjects (like <see cref="Line"/>)
        /// dont have children.
        /// </summary>
        int NumChildren { get; }
        /// <summary>
        /// Returns the child with the given index. See <see cref="HasChildren"/>.
        /// </summary>
        /// <param name="Index">index of required child</param>
        /// <returns>this child</returns>
        IGeoObject Child(int Index);
        /// <summary>
        /// Returns the owner of this GeoObject. Each GeoObject has only one owner.
        /// This might be a <see cref="Model"/> or a GeoObject derived from <see cref="Block"/>.
        /// </summary>
        IGeoObjectOwner Owner { get; set; }
        /// <summary>
        /// Copies the geometrical aspects of the given GeoObject to this GeoObject. Both objects
        /// must be of the same type. The attributes are not copied.
        /// </summary>
        /// <param name="ToCopyFrom">GeoObject to copy from</param>
        void CopyGeometry(IGeoObject ToCopyFrom);
        /// <summary>
        /// Copies the attributes from the given GeoObject to this GeoObject. The geometry remains unchanged.
        /// </summary>
        /// <param name="ToCopyFrom">GeoObject to copy from</param>
        void CopyAttributes(IGeoObject ToCopyFrom);
        /// <summary>
        /// Event that must be provided by each GeoObject. This event will be fired when
        /// the GeoObject is about to change (either geometrical aspects or attributes).
        /// </summary>
        event ChangeDelegate WillChangeEvent;
        /// <summary>
        /// Event that must be provided by each GeoObject. This event will be fired when
        /// the GeoObject did change (either geometrical aspects or attributes).
        /// </summary>
        event ChangeDelegate DidChangeEvent;
        /// <summary>
        /// Gets a <see cref="IPropertyEntry"/> object that represents the properties of
        /// this geoobject. The result will be used to display the properties in the
        /// control center.
        /// </summary>
        /// <param name="Frame">IFrame reference used to check settings</param>
        /// <returns>properties</returns>
        IPropertyEntry GetPropertyEntry(IFrame Frame);
        /// <summary>
        /// Gets a list of <see cref="IPropertyEntry"/> objects that represent the non geometric
        /// properties of this geoobject. This list will be used during construct actions (e.g.
        /// when interactively drawing that object) to display properties like color or layer.
        /// </summary>
        /// <param name="Frame">IFrame reference used to check settings</param>
        /// <returns>list of properties</returns>
        IPropertyEntry[] GetAttributeProperties(IFrame Frame);
        /// <summary>
        /// Returns a bounding box of the object. The object must fir into this cube.
        /// There may be a smaller cube that contains the object if it is to expensive to
        /// calculate the exact cube.
        /// </summary>
        /// <returns>the bounding box</returns>
        BoundingBox GetBoundingBox();
        /// <summary>
        /// When an IGeoObject changes the context that contains the lists of attributes
        /// it must replace its attributes by those given in the new context. If there are
        /// no appropriate attributes in the new context, these attributes must be included
        /// int this new context. This happens when drag and drop operations are executed
        /// or when a model is copied from one project to another project.
        /// <see cref="IGeoObjectImpl"/> contains a complete implementation regarding
        /// the attributes <see cref="Style"/>, <see cref="Layer"/>, <see cref="ColorDef"/>,
        /// <see cref="LineWidth"/>, <see cref="LinePattern"/>, <see cref="HatchStyle"/> and <see cref="DimensionStyle"/>
        /// </summary>
        /// <param name="alc">The context, usually a Project which contains the attribute lists</param>
        void UpdateAttributes(IAttributeListContainer alc);
        /// <summary>
        /// Gets the user data collection for this GeoObject. This is the way to connect your own
        /// objects with a GeoObject. See <see cref="UserData"/>.
        /// </summary>
        UserData UserData { get; }
        /// <summary>
        /// Returns true if this object uses the attribute in the parameter.
        /// Attributes may be CADability objects like <see cref="Layer"/> etc.
        /// or any user defined objects.
        /// </summary>
        /// <param name="Attribute">attribut to check</param>
        /// <returns>true if used by this GeoObject</returns>
        bool IsAttributeUsed(object Attribute);
        /// <summary>
        /// Sets an attribut to the GeoObject. There are the following types (keys) of attributes
        /// predefined in CADability, which can be set with this method:
        /// <list type="">
        /// <item> "Layer": sets a <see cref="Layer"/></item>
        /// <item> "ColorDef": sets a <see cref="ColorDef"/></item>
        /// <item> "LineWidth": sets a <see cref="LineWidth"/></item>
        /// <item> "LinePattern": sets a <see cref="LinePattern"/></item>
        /// <item> "HatchStyle": sets a <see cref="HatchStyle"/></item>
        /// <item> "DimensionStyle": sets a <see cref="DimensionStyle"/></item>
        /// <item> "Style": sets a <see cref="Style"/></item>
        /// </list>
        /// Other attributes may be provided by the user.
        /// </summary>
        /// <param name="key">key or typename of attribute to set</param>
        /// <param name="toSet">attribute</param>
        void SetNamedAttribute(string key, INamedAttribute toSet);
        /// <summary>
        /// Gets an attribut from the GeoObject. There are the following types (keys) of attributes
        /// predefined in CADability, which can be set with this method:
        /// <list type="">
        /// <item> "Layer": sets a <see cref="Layer"/></item>
        /// <item> "ColorDef": sets a <see cref="ColorDef"/></item>
        /// <item> "LineWidth": sets a <see cref="LineWidth"/></item>
        /// <item> "LinePattern": sets a <see cref="LinePattern"/></item>
        /// <item> "HatchStyle": sets a <see cref="HatchStyle"/></item>
        /// <item> "DimensionStyle": sets a <see cref="DimensionStyle"/></item>
        /// <item> "Style": sets a <see cref="Style"/></item>
        /// </list>
        /// Other attributes may be provided by the user.
        /// </summary>
        /// <param name="key">key or typename of the required attribute</param>
        /// <returns>the attribute or null, if there is no such attribute</returns>
        INamedAttribute GetNamedAttribute(string key);
        /// <summary>
        /// Gets all attributes that this GeoObject posesses.
        /// </summary>
        INamedAttribute[] Attributes { get; }
        /// <summary>
        /// Gets all custom attributes attached to this object
        /// </summary>
        string[] CustomAttributeKeys { get; }
        /// <summary>
        /// This method is called to notify the object of an attribute that changed some of
        /// its properties. The objects returns true, if it needs to be repainted.
        /// </summary>
        /// <param name="attribute"></param>
        bool AttributeChanged(INamedAttribute attribute);
        /// <summary>
        /// Notifies about the begin and end of a modification with the mouse
        /// </summary>
        /// <param name="sender">the causer</param>
        /// <param name="propertyName">name of the property beeing changed</param>
        /// <param name="startModify">true: beginning, false: ending</param>
        /// <returns></returns>
        bool ModifyWithMouse(object sender, string propertyName, bool startModify);
        /// <summary>
        /// Asks the object to enumerate all its possible snap points according to the
        /// required modes defined by the parameter.
        /// </summary>
        /// <param name="spf">definition and collection of snap points</param>
        void FindSnapPoint(SnapPointFinder spf);
        /// <summary>
        /// Determins whether the GeoObject has valid data (e.g. to be added to a model).
        /// E.g. a line where the startpoint is identical to the endpoint or a circle with
        /// radius &lt;=0.0 is considered invalid.
        /// </summary>
        /// <returns>true, if valid, false otherwise</returns>
        bool HasValidData();
        /// <summary>
        /// Returns a description of the GeoObject which is used in the control center
        /// </summary>
        /// <returns>a short description</returns>
        string Description { get; }
        /// <summary>
        /// Called before PaintTo3D, not collected in the DisplayList
        /// </summary>
        /// <param name="paintTo3D"></param>
        void PrePaintTo3D(IPaintTo3D paintTo3D);
        /// <summary>
        /// Paints the object with the methods of <paramref name="paintTo3D"/>: lines, triangles, text... The views implement
        /// <see cref="IPaintTo3D"/> (with OpenGL or GDI) and collect what the object paints in a display list, so this is
        /// called rarely, after <see cref="PrepareDisplayList"/> has done the expensive work (triangulation, approximation).
        /// </summary>
        /// <param name="paintTo3D">where to paint</param>
        void PaintTo3D(IPaintTo3D paintTo3D);
        /// <summary>
        /// Paints the object into the display lists of a view, sorted by category: the object adds itself, or its parts,
        /// to <paramref name="lists"/> as faces, edges, curves, text... with their layer, so that the view can draw the categories
        /// in the right order and with the right settings (e.g. edges on top of faces). Simple objects add themselves as a whole,
        /// solids and shells add their faces and edges separately.
        /// </summary>
        /// <param name="paintTo3D">the paint interface of the view</param>
        /// <param name="lists">the display lists to add to</param>
        void PaintTo3DList(IPaintTo3D paintTo3D, ICategorizedDisplayLists lists);
        /// <summary>
        /// This method will be called from a background thread when a higher precision
        /// displaylist is needed. The object should do all the necessary calculation
        /// to produce a display list with the required precision. The display list
        /// will later be acquired by a call to PaintTo3DList (or PaintTo3D) from the main thred
        /// because the display dirvers are not multithread enabled.
        /// </summary>
        /// <param name="precision">The required precision</param>
        void PrepareDisplayList(double precision);
        /// <summary>
        /// A number that is unique among all objects of this process. Used to identify objects, e.g. as keys in dictionaries.
        /// </summary>
        int UniqueId { get; }
        /// <summary>
        /// The kind of object for the purpose of the default styles (see <see cref="Style.EDefaultFor"/>):
        /// <see cref="Project.SetDefaults"/> gives the object the default style of this kind.
        /// </summary>
        Style.EDefaultFor PreferredStyle { get; }
        /// <summary>
        /// Returns the 2d extent of the object as it appears in the given projection, in the coordinates of the
        /// projection's plane (not in pixels).
        /// </summary>
        /// <param name="projection">the projection</param>
        /// <param name="extentPrecision"><see cref="ExtentPrecision.Exact"/> for the exact extent, <see cref="ExtentPrecision.Raw"/>
        /// for a quick estimate that may be larger</param>
        /// <returns>the extent in the projection's 2d coordinates</returns>
        BoundingRect GetExtent(Projection projection, ExtentPrecision extentPrecision);
        /// <summary>
        /// Returns an item for a 2d quad tree of the projected objects, used for hit tests in a projection: it knows the
        /// 2d extent of the object, whether a 2d rectangle hits it, and the depth (z position) of the object at a 2d point.
        /// Composite objects (blocks, solids, paths) return a collection of the items of their parts.
        /// </summary>
        /// <param name="projection">the projection</param>
        /// <param name="extentPrecision">precision of the extent, see <see cref="GetExtent(Projection, ExtentPrecision)"/></param>
        /// <returns>the item for the quad tree</returns>
        IQuadTreeInsertableZ GetQuadTreeItem(Projection projection, ExtentPrecision extentPrecision);
        /// <summary>
        /// The objects this object consists of and owns, e.g. the shells of a solid or the faces of a shell. Empty for
        /// simple objects.
        /// </summary>
        IGeoObject[] OwnedItems { get; }
        /// <summary>
        /// Whether the object is displayed. Invisible objects stay in the model, are saved and take part in the extent, but
        /// are not drawn and not picked.
        /// </summary>
        bool IsVisible { get; set; }
        /// <summary>
        /// Propagates the layer and color from the owner (usually a <see cref="BlockRef"/>) to this object.
        /// </summary>
        /// <param name="layer">The layer</param>
        /// <param name="colorDef">The color</param>
        void PropagateAttributes(Layer layer, ColorDef colorDef);
        /// <summary>
        /// Decomposes the object into simpler objects, e.g. a block into its children, a path into its curves or a shell into
        /// its faces. Returns null when there is nothing simpler.
        /// </summary>
        /// <returns>the parts, or null</returns>
        GeoObjectList Decompose();
        /// <summary>
        /// Gets or sets an actuator or drive that defines the mechanical constraint or degree of freedom for this object
        /// Used for animation, static objects dont have an actuator (null)
        /// </summary>
        IDrive Actuator { get; set; }
    }

    internal class GeoObjectComparer : IEqualityComparer<IGeoObject>
    {
        public GeoObjectComparer()
        {
        }
        #region IEqualityComparer<IGeoObject> Members

        bool IEqualityComparer<IGeoObject>.Equals(IGeoObject x, IGeoObject y)
        {
            return x.UniqueId == y.UniqueId;
        }

        int IEqualityComparer<IGeoObject>.GetHashCode(IGeoObject obj)
        {
            return obj.UniqueId;
        }

        #endregion
    }

    /// <summary>
    /// Exception type thrown by GeoObjects
    /// </summary>

    public class GeoObjectException : System.ApplicationException
    {
        /// <summary>
        /// Kind of exception
        /// </summary>
        public enum tExceptionType
        {
            /// <summary>
            /// This GeoObject has no children
            /// </summary>
            NoChildren,
            /// <summary>
            /// The property page is invalid
            /// </summary>
            InvalidPropertyPage
        };
        /// <summary>
        /// Gets the kind of exception
        /// </summary>
        public tExceptionType ExceptionType;
        internal GeoObjectException(tExceptionType ExceptionType)
        {
            this.ExceptionType = ExceptionType;
        }
    }

    /// <summary>
    /// This class helps to implement IGeoObject by implementing some IGeoObject methods
    /// in a default way and by offering some helper methods.
    /// </summary>
    public abstract class IGeoObjectImpl : IGeoObject,
        ISerializable, IFeedBack, ICloneable
    {
#if DEBUG
        internal static int InstanceCounter = 0;
        class DebugCommandHandler : ICommandHandler
        {
            IGeoObjectImpl go;
            public DebugCommandHandler(IGeoObjectImpl go)
            {
                this.go = go;
            }

            bool ICommandHandler.OnCommand(string MenuId)
            {
                if (MenuId == "MenuId.ToggleDebugFlag")
                {
                    if (go.UserData.Contains("DebugFlag")) go.UserData.Remove("DebugFlag");
                    else go.UserData.Add("DebugFlag", true);
                    return true;
                }
                return false;
            }

            bool ICommandHandler.OnUpdateCommand(string MenuId, CommandState CommandState)
            {
                if (MenuId == "MenuId.ToggleDebugFlag")
                {
                    CommandState.Checked = go.UserData.Contains("DebugFlag");
                    CommandState.Radio = true;
                    return true;
                }
                return false;
            }
            void ICommandHandler.OnSelected(MenuWithHandler selectedMenuItem, bool selected) { }
        }
#endif
        private Layer layer;
        /// <summary>
        /// True when the layer of this object is the layer of the object that owns it (<see cref="CADability.Attribute.Layer.FromParent"/>).
        /// <see cref="layer"/> is only a fallback then, for the time the object is not owned by a GeoObject: the layer it
        /// had where it was copied or read from, or null.
        /// </summary>
        private bool layerFromParent;
        private Style style;
        private SortedList userAttributes;
        private bool visible;
        private IDrive actuator;
        /// <summary>
        /// Each call to <see cref="FireWillChange"/> increments this value, each call to
        /// <see cref="FireDidChange"/> decrements this value. If isChanging is 0
        /// then the object is in a stable state.
        /// </summary>
        protected int isChanging; // wenn >0, dann läuft gerade eine Änderung von WillChage-DidChange
        /// <summary>
        /// An ApplicationException thrown when an error happens during a change operation.
        /// </summary>
        protected class ChangingException : ApplicationException
        {
            internal ChangingException(string message)
                : base(message)
            {
            }
        }
        /// <summary>
        /// Helper class to wrap the setting of an attribute. Usually used in this way:
        /// <code>
        ///     using (new ChangingAttribute(this,atrName,attribute))
        ///     {
        ///         // ... set the attribute here ...
        ///     }
        /// </code>
        /// This will call <see cref="FireWillChange"/> before the attribute is changed
        /// and <see cref="FireDidChange"/> after the attribute was changed.
        /// </summary>
        protected class ChangingAttribute : Changing
        {
            /// <summary>
            /// Creates a <see cref="Changing{T}"/> for the change of an attribute of <paramref name="geoObject"/>: the change is
            /// reported with <see cref="GeoObjectChange.OnlyAttributeChanged"/> set, and undo restores <paramref name="oldValue"/>
            /// through the property <paramref name="propertyName"/>. Use it as
            /// <c>using (ChangingAttribute.Create(this, colorDef)) { colorDef = value; }</c> in the setter of the attribute
            /// property; the compiler supplies the property name.
            /// </summary>
            /// <typeparam name="T">the type of the attribute</typeparam>
            /// <param name="geoObject">the object being changed</param>
            /// <param name="oldValue">the value of the attribute before the change</param>
            /// <param name="propertyName">the name of the property being set; supplied by the compiler when omitted</param>
            /// <returns>the object to dispose when the change is done</returns>
            new public static Changing<T> Create<T>(IGeoObjectImpl geoObject, T oldValue, [CallerMemberName] string propertyName = null) where T : INamedAttribute
                => new Changing<T>(geoObject, oldValue, true, propertyName);

            /// <summary>
            /// Creates a ChangingAttribute
            /// </summary>
            /// <param name="geoObject">causing GeoObject</param>
            /// <param name="propertyName">name of the property to set the attribute</param>
            /// <param name="propertyValue">the attribute beeing set</param>
            public ChangingAttribute(IGeoObjectImpl geoObject, string propertyName, object propertyValue)
                :
                base(geoObject, false, true, propertyName, propertyValue)
            {
            }
        }
        /// <summary>
        /// Wraps a change of the property <paramref name="propertyName"/> of <paramref name="geoObject"/> for code outside
        /// the class of the object: the returned object raises <see cref="WillChangeEvent"/> at once, with the current value
        /// of the property (read by reflection) as the value to restore on undo, and raises <see cref="DidChangeEvent"/> when
        /// it is disposed. Not used within CADability itself.
        /// </summary>
        /// <param name="geoObject">the object to change</param>
        /// <param name="propertyName">the name of a public property of the object that has a getter and a setter</param>
        /// <returns>the object to dispose when the change is done</returns>
        public static IDisposable MakeChange(IGeoObjectImpl geoObject, string propertyName)
        {
            return new Changing(geoObject, propertyName);
        }

        /// <summary>
        /// A performance optimized version of <see cref="Changing"/>, without reflection and minimal allocations.
        /// </summary>
        /// <typeparam name="T">The type of the value being changed.</typeparam>
        protected readonly struct Changing<T> : IDisposable
        {
            private readonly IGeoObjectImpl _geoObject;
            private readonly T _oldValue;
            private readonly bool _isAttribute;
            private readonly string _propertyName;
            private readonly GeoObjectChange _change;

            /// <summary>
            /// Starts a change of <paramref name="geoObject"/>. Changes may be nested; if this is the outermost change and
            /// someone listens, <see cref="IGeoObjectImpl.FireWillChange"/> is called with a <see cref="GeoObjectChange"/> that
            /// names the property and its old value, so that undo can set the property back. Dispose the struct when the change
            /// is done. Usually created through <see cref="Changing.Create{T}"/> or <see cref="ChangingAttribute.Create{T}"/>.
            /// </summary>
            /// <param name="geoObject">the object being changed</param>
            /// <param name="oldValue">the value of the property before the change</param>
            /// <param name="isAttribute">true if only an attribute changes and not the geometry, see <see cref="GeoObjectChange.OnlyAttributeChanged"/></param>
            /// <param name="propertyName">the name of the property being changed; supplied by the compiler when omitted</param>
            public Changing(IGeoObjectImpl geoObject, T oldValue, bool isAttribute, [CallerMemberName] string propertyName = null)
            {
                _geoObject = geoObject;
                _oldValue = oldValue;
                _isAttribute = isAttribute;
                _propertyName = propertyName;
                _change = null;
                if (_geoObject.isChanging++ == 0 && (_geoObject.WillChangeEvent != null || _geoObject.owner is Edge))
                {
                    // only allocate and fire the event if this is the outermost change and there are subscribers (an edge reports the change, see FireWillChange)
                    _change = new GeoObjectChange(_geoObject, propertyName, _oldValue) { OnlyAttributeChanged = isAttribute };
                    _geoObject.FireWillChange(_change);
                }
            }

            /// <summary>
            /// Ends the change. When this was the outermost change, <see cref="IGeoObjectImpl.FireDidChange"/> is called, which
            /// raises <see cref="IGeoObjectImpl.DidChangeEvent"/> and <see cref="IGeoObjectImpl.FeedBackChangedEvent"/>.
            /// </summary>
            public void Dispose()
            {
                if (--_geoObject.isChanging == 0 && (_geoObject.DidChangeEvent != null || _geoObject.FeedBackChangedEvent != null || _geoObject.owner is Edge))
                {
                    _geoObject.FireDidChange(_change ?? new GeoObjectChange(_geoObject, _propertyName, _oldValue) { OnlyAttributeChanged = _isAttribute });
                }
            }
        }

        /// <summary>
        /// Helper class to wrap any changing of this GeoObject. Usually used in this way:
        /// <code>
        ///     using (new Changing(this,...))
        ///     {
        ///         // ... make the change here ...
        ///     }
        /// </code>
        /// This will call <see cref="FireWillChange"/> before the GeoObject is changed
        /// and <see cref="FireDidChange"/> after the GeoObject was changed with the appropriate parameters.
        /// Changig takes nested changes into account and raises the events only at the outermost level.
        /// </summary>
        protected class Changing : IDisposable
        {
            /// <summary>
            /// Creates a <see cref="Changing{T}"/> for a change of the geometry of <paramref name="geoObject"/> through the
            /// property <paramref name="propertyName"/>: undo sets the property back to <paramref name="oldValue"/>. Use it as
            /// <c>using (Changing.Create(this, startPoint)) { startPoint = value; }</c> in the setter of the property; the
            /// compiler supplies the property name. Unlike the constructors of <see cref="Changing"/> it uses no reflection and
            /// allocates only when the events are actually raised.
            /// </summary>
            /// <typeparam name="T">the type of the property</typeparam>
            /// <param name="geoObject">the object being changed</param>
            /// <param name="oldValue">the value of the property before the change</param>
            /// <param name="propertyName">the name of the property being set; supplied by the compiler when omitted</param>
            /// <returns>the object to dispose when the change is done</returns>
            public static Changing<T> Create<T>(IGeoObjectImpl geoObject, T oldValue, [CallerMemberName] string propertyName = null)
                => new Changing<T>(geoObject, oldValue, false, propertyName);

            private IGeoObjectImpl geoObject; // Rückverweis
            private GeoObjectChange Change;
            private PropertyInfo FindProperty(object o, string propname)
            {
                PropertyInfo propertyInfo = o.GetType().GetProperty(propname);
                if (propertyInfo == null)
                {   // speziell für ERSACAD: dort haben wg. der flexiblen Namensvergabe die Properties manchmal
                    // einen prefix, der nicht entsprechend geändert wird. Hier wird, wenn eine passende Property
                    // nicht gefunden wird, eine solche gesucht, die mit dem namen endet. Ggf könnte man auch den Typ sicherstellen
                    PropertyInfo[] props = o.GetType().GetProperties();
                    for (int i = 0; i < props.Length; i++)
                    {
                        if (props[i].Name.EndsWith(propname, true, CultureInfo.InvariantCulture))
                        {
                            propertyInfo = props[i];
                            break;
                        }
                    }
                }
                return propertyInfo;
            }
            /// <summary>
            /// Sets <see cref="GeoObjectChange.NoUndoNecessary"/> to true for the
            /// parameter of the call to <see cref="FireWillChange"/>
            /// and <see cref="FireDidChange"/>.
            /// </summary>
            public void NoUndoNecessary()
            {
                Change.NoUndoNecessary = true;
            }
            /// <summary>
            /// Changing a property, that has public get and set methods, and has only
            /// one property with this name. On construction the value of that property
            /// will be requested by a reflection call to "get_PropertyName"
            /// </summary>
            /// <param name="geoObject">The GeoObject</param>
            /// <param name="PropertyName">The Name of the property</param>
            public Changing(IGeoObjectImpl geoObject, string PropertyName)
            {
                ++geoObject.isChanging;
                this.geoObject = geoObject;
                if (geoObject.isChanging <= 1)
                {
                    PropertyInfo propertyInfo = FindProperty(geoObject, PropertyName);
                    if (propertyInfo == null) throw new ChangingException("unable to find property " + PropertyName);
                    MethodInfo mi = propertyInfo.GetGetMethod();
                    if (mi == null) throw new ChangingException("unable to find get-property " + PropertyName);
                    Change = new GeoObjectChange(geoObject, PropertyName, mi.Invoke(geoObject, new object[0]));
                    geoObject.FireWillChange(Change);
                }
            }
            /// <summary>
            /// Changing a GeoObject with a specification on how to undo that change.
            /// Undo might be performed later vie reflection. So we need the name of the method
            /// here and the parameters for that method.
            /// </summary>
            /// <param name="geoObject">the GeoObject</param>
            /// <param name="noUndo">true if no undo is required, false otherwise</param>
            /// <param name="onlyAttribute">true if only an attribute is changed not the geometry</param>
            /// <param name="MethodOrPropertyName">name of a public method that might be called later by undo</param>
            /// <param name="Parameters">parameters for the method</param>
            public Changing(IGeoObjectImpl geoObject, bool noUndo, bool onlyAttribute, string MethodOrPropertyName, params object[] Parameters)
            {
                ++geoObject.isChanging;
                this.geoObject = geoObject;
                if (geoObject.isChanging <= 1)
                {
                    Change = new GeoObjectChange(geoObject, MethodOrPropertyName, Parameters);
                    Change.NoUndoNecessary = noUndo;
                    Change.OnlyAttributeChanged = onlyAttribute;
                    geoObject.FireWillChange(Change);
                }
            }
            /// <summary>
            /// Changing geometrical aspects of an GeoObject. A <see cref="Clone"/> of this GeoObject is
            /// made and saved and <see cref="CopyGeometry"/> might be called with that clone later
            /// when there is an undo.
            /// </summary>
            /// <param name="geoObject">the GeoObject</param>
            public Changing(IGeoObjectImpl geoObject)
            {
                ++geoObject.isChanging;
                this.geoObject = geoObject;
                if (geoObject.isChanging <= 1)
                {
                    Change = new GeoObjectChange(geoObject, "CopyGeometry", geoObject.Clone());
                    geoObject.FireWillChange(Change);
                }
            }
            /// <summary>
            /// Changing geometrical aspects of an GeoObject. A <see cref="Clone"/> of this GeoObject is
            /// made and saved and <see cref="CopyGeometry"/> might be called with that clone later
            /// when there is an undo.
            /// </summary>
            /// <param name="geoObject">the GeoObject</param>
            /// <param name="UndoNecessary">true, if undo is required</param>
            /// <param name="onlyAttribute">true, if only an attribute is changed in contrast to a change of the geometry</param>
            public Changing(IGeoObjectImpl geoObject, bool UndoNecessary, bool onlyAttribute)
            {
                ++geoObject.isChanging;
                this.geoObject = geoObject;
                if (geoObject.isChanging <= 1)
                {
                    Change = new GeoObjectChange(geoObject, "CopyGeometry", geoObject.Clone());
                    if (!UndoNecessary) NoUndoNecessary();
                    Change.OnlyAttributeChanged = onlyAttribute;
                    geoObject.FireWillChange(Change);
                }
            }
            /// <summary>
            /// Changing geometrical aspects of an GeoObject. A <see cref="Clone"/> of this GeoObject is
            /// made and saved and <see cref="CopyGeometry"/> might be called with that clone later
            /// when there is an undo.
            /// </summary>
            /// <param name="geoObject">the GeoObject</param>
            /// <param name="UndoNecessary">true, if undo is required</param>
            public Changing(IGeoObjectImpl geoObject, bool UndoNecessary)
            {
                ++geoObject.isChanging;
                this.geoObject = geoObject;
                if (geoObject.isChanging <= 1)
                {
                    Change = new GeoObjectChange(geoObject, "CopyGeometry", geoObject.Clone());
                    if (!UndoNecessary) NoUndoNecessary();
                    geoObject.FireWillChange(Change);
                }
            }
            /// <summary>
            /// Changing a GeoObject with a specification on how to undo that change.
            /// Undo might be performed later vie reflection. So we need the name of the method
            /// here and the parameters for that method.
            /// </summary>
            /// <param name="geoObject">the GeoObject</param>
            /// <param name="MethodOrPropertyName">name of a public method that might be called later by undo</param>
            /// <param name="Parameters">parameters for the method</param>
            public Changing(IGeoObjectImpl geoObject, string MethodOrPropertyName, params object[] Parameters)
            {
#if DEBUG
                if (geoObject.UniqueId == 9093)
                {
                    if (geoObject is Ellipse)
                    {

                    }
                }
#endif
                ++geoObject.isChanging;
                this.geoObject = geoObject;
                if (geoObject.isChanging <= 1)
                {
                    Change = new GeoObjectChange(geoObject, MethodOrPropertyName, Parameters);
                    geoObject.FireWillChange(Change);
                }
            }
            /// <summary>
            /// Changing a GeoObject with a single <see cref="GeoObjectList"/> as the parameter for the undo
            /// method, e.g. undoing <see cref="Block.Add(GeoObjectList)"/> by calling Remove with that list.
            /// See the according constructor of <see cref="ReversibleChange"/> for why this overload is
            /// required: without it the list would be spread into one parameter per contained object and
            /// the undo would silently do nothing.
            /// </summary>
            /// <param name="geoObject">the GeoObject</param>
            /// <param name="MethodOrPropertyName">name of a public method that might be called later by undo</param>
            /// <param name="Parameter">the list to pass as a single parameter</param>
            public Changing(IGeoObjectImpl geoObject, string MethodOrPropertyName, GeoObjectList Parameter)
                : this(geoObject, MethodOrPropertyName, new object[] { Parameter })
            {
            }
            /// <summary>
            /// Changing a GeoObject with a specification on how to undo that change.
            /// Undo might be performed later vie reflection. So we need the name of the method
            /// here and the parameters for that method. The method must be in the given interface.
            /// </summary>
            /// <param name="geoObject">the GeoObject</param>
            /// <param name="interfaceForMethod">the type of the interface which contains the method</param>
            /// <param name="MethodOrPropertyName">name of a public method that might be called later by undo</param>
            /// <param name="Parameters">parameters for the method</param>
            public Changing(IGeoObjectImpl geoObject, Type interfaceForMethod, string MethodOrPropertyName, params object[] Parameters)
            {
                ++geoObject.isChanging;
                this.geoObject = geoObject;
                if (geoObject.isChanging <= 1)
                {
                    Change = new GeoObjectChange(geoObject, interfaceForMethod, MethodOrPropertyName, Parameters);
                    geoObject.FireWillChange(Change);
                }
            }
            /// <summary>
            /// Implements IDisposable.Dispose. Calls <see cref="FireDidChange"/> when not inside a nested
            /// changing.
            /// </summary>
            public virtual void Dispose()
            {
                --geoObject.isChanging;
                if (geoObject.isChanging == 0)
                {
                    //geoObject.paintFacesCache.Clear();
                    //geoObject.paintCurvesCache.Clear();
                    geoObject.FireDidChange(Change);
                }
            }
        }
        internal static int UniqueIdCounter = 0;
        private int uniqueId;
        /// <summary>
        /// Constructor that initializes some members. Must always be called
        /// </summary>
        protected IGeoObjectImpl()
        {
#if DEBUG
            ++InstanceCounter;
#endif
            userData = new UserData();
            //paintFacesCache = new Dictionary<IPaintTo3D, IPaintTo3DList>();
            //paintCurvesCache = new Dictionary<IPaintTo3D, IPaintTo3DList>();
            isModifyingWithMouse = false;
            // objects created at the same time on different threads (parallel STEP import, boolean operations) must
            // not share an id: UniqueId orders objects in CompareTo and identifies them in the display lists
            uniqueId = System.Threading.Interlocked.Increment(ref UniqueIdCounter);
            visible = true;
#if DEBUG
            if (5845 == uniqueId)
            {

            }
#endif
        }
        /// <summary>
        /// Constructor required by deserialization
        /// </summary>
        /// <param name="info">SerializationInfo</param>
        /// <param name="context">StreamingContext</param>
        protected IGeoObjectImpl(SerializationInfo info, StreamingContext context)
            : this()
        {
            //userData = info.GetValue("UserData", typeof(UserData)) as UserData;
            //layer = InfoReader.Read(info, "Layer", typeof(Layer)) as Layer;
            //style = InfoReader.Read(info, "Style", typeof(Style)) as Style;
            //try
            //{
            //    userAttributes = InfoReader.Read(info, "UserAttributes", typeof(SortedList)) as SortedList;
            //}
            //catch (SerializationException)
            //{
            //    userAttributes = null;
            //}
            //try
            //{
            //    actuator = info.GetValue("Actuator", typeof(IDrive)) as IDrive;
            //}
            //catch (SerializationException)
            //{
            //    actuator = null;
            //}

            // Exception hier ist katastrophal fürs Einlesen (Performance) mit Tabelle viel schneller
            // leider gibt es kein "info.Contains"
            SerializationInfoEnumerator e = info.GetEnumerator();
            while (e.MoveNext())
            {
                switch (e.Name)
                {
                    case "UserData":
                        userData = e.Value as UserData;
                        break;
                    case "Layer":
                        layer = e.Value as Layer;
                        break;
                    case "Style":
                        style = e.Value as Style;
                        break;
                    case "UserAttributes":
                        userAttributes = e.Value as SortedList;
                        break;
                    case "Actuator":
                        actuator = e.Value as IDrive;
                        break;
                }
            }

            // visible wird nicht gespeichert, soll nur währen der Sitzung gelten
            //try
            //{
            //    visible = info.GetBoolean("Visible");
            //}
            //catch (SerializationException)
            //{
            //    visible = true;
            //}
        }
        /// <summary>
        /// Constructor for derived classes that read the legacy binary serialization themselves by enumerating the
        /// <see cref="SerializationInfo"/>, which is faster than looking up each value by name. They call this constructor
        /// instead of <see cref="IGeoObjectImpl(SerializationInfo, StreamingContext)"/> and pass the entries that belong to
        /// this base class to <see cref="SetSerializationValue"/>.
        /// </summary>
        /// <param name="context">the context of the deserialization</param>
        protected IGeoObjectImpl(StreamingContext context)
            : this()
        {   // nur für das tabellarische Einlesen
        }

        /// <summary>
        /// Stores one entry of the legacy binary serialization that belongs to this base class ("UserData", "Layer",
        /// "Style", "UserAttributes" or "Actuator"); entries with other names are ignored. Called by derived classes that
        /// enumerate the <see cref="SerializationInfo"/> themselves, see <see cref="IGeoObjectImpl(StreamingContext)"/>.
        /// </summary>
        /// <param name="Name">the name of the entry</param>
        /// <param name="Value">the deserialized value of the entry</param>
        protected void SetSerializationValue(string Name, object Value)
        {
            switch (Name)
            {
                case "UserData":
                    userData = Value as UserData;
                    break;
                case "Layer":
                    layer = Value as Layer;
                    break;
                case "Style":
                    style = Value as Style;
                    break;
                case "UserAttributes":
                    userAttributes = Value as SortedList;
                    break;
                case "Actuator":
                    actuator = Value as IDrive;
                    break;
            }
        }
#if DEBUG
        ~IGeoObjectImpl()
        {
            --InstanceCounter;
        }
#endif
        /// <summary>
        /// A number that is unique among all GeoObjects of this process. It is assigned when the object is constructed and
        /// is not saved. It orders objects in <see cref="IComparable.CompareTo(object)"/> and identifies them, e.g. as keys
        /// in dictionaries and in display lists.
        /// </summary>
        public int UniqueId { get { return uniqueId; } }
        /// <summary>
        /// Event that is raised when the GeoObject is about to change.
        /// </summary>
        public event ChangeDelegate WillChangeEvent;
        /// <summary>
        /// Event that is raised when the GeoObject did change.
        /// </summary>
        public event ChangeDelegate DidChangeEvent;
        /// <summary>
        /// Raised after every change of this object, together with <see cref="DidChangeEvent"/>, but without the details of
        /// the change. Implements <see cref="IFeedBack.FeedBackChangedEvent"/>, so that any GeoObject can serve as the
        /// feedback object of an <see cref="Actions.Action"/>, which repaints the feedback when the event is raised.
        /// </summary>
        public event FeedBackChangedDelegate FeedBackChangedEvent;
        /// <summary>
        /// Helper method to rais the <see cref="WillChangeEvent"/>.
        /// </summary>
        /// <param name="Change">type of chage that is about to happen</param>
        protected void FireWillChange(GeoObjectChange Change)
        {
            if (WillChangeEvent != null) WillChangeEvent(this, Change);
            ReportingOwnerOfEdge(Change)?.FireWillChange(Change);
        }
        /// <summary>
        /// Helper method to raise the <see cref="DidChangeEvent"/>.
        /// </summary>
        /// <param name="Change">type of chage that did happen</param>
        protected void FireDidChange(GeoObjectChange Change)
        {
            if (DidChangeEvent != null) DidChangeEvent(this, Change);
            if (FeedBackChangedEvent != null) FeedBackChangedEvent(this);
            ReportingOwnerOfEdge(Change)?.FireDidChange(Change);
        }
        /// <summary>
        /// Nobody subscribes to the change events of the curve of an <see cref="Edge"/>. When an attribute of such a curve
        /// changes, e.g. the color of an edge picked in a view, the solid, shell or face the edge belongs to reports the change
        /// in its place, so that it is repainted and the change can be undone. Geometric changes of an edge curve are not
        /// reported: they are part of a change of the solid, shell or face, which reports it itself.
        /// </summary>
        private IGeoObjectImpl ReportingOwnerOfEdge(GeoObjectChange change)
        {
            if (!(owner is Edge edge) || change == null || !change.OnlyAttributeChanged) return null;
            IGeoObjectImpl res = edge.Owner as IGeoObjectImpl; // a face, or a shell if the edge connects two faces
            while (res != null)
            {
                if (res.isChanging > 0) return null; // it is being changed and reports this change itself, if necessary
                if (!(res.owner is Shell || res.owner is Solid)) return res;
                res = res.owner as IGeoObjectImpl;
            }
            return null;
        }
        /// <inheritdoc/>
        public abstract void Modify(ModOp m);
        /// <summary>
        /// Modify with the inverse modification. Calls Modify(m.GetInverse());
        /// </summary>
        /// <param name="m"></param>
        public virtual void ModifyInverse(ModOp m)
        {
            Modify(m.GetInverse());
        }
        /// <inheritdoc/>
        public abstract IGeoObject Clone();
        /// <summary>
        /// Overrides <see cref="IGeoObject.HasChildren"/>. The deafult implementation returns false.
        /// </summary>
        /// <returns></returns>
        public virtual bool HasChildren()
        {
            return false;
        }
        /// <summary>
        /// Overrides <see cref="IGeoObject.NumChildren"/>. The default implementation returns 0.
        /// </summary>
        public virtual int NumChildren
        {
            get
            {
                return 0;
            }
        }
        /// <summary>
        /// Overrides <see cref="IGeoObject.Child"/>. The default implementation throws
        /// a <see cref="GeoObjectException"/> <see cref="GeoObjectException.tExceptionType.NoChildren"/>.
        /// </summary>
        /// <param name="Index"></param>
        /// <returns></returns>
        public virtual IGeoObject Child(int Index)
        {
            throw new GeoObjectException(GeoObjectException.tExceptionType.NoChildren);
        }
        private IGeoObjectOwner owner;
        /// <summary>
        /// Overrides <see cref="IGeoObject.Owner"/>. Fully implements set and get property
        /// and saves the value in a private member.
        /// </summary>
        public virtual IGeoObjectOwner Owner
        {
            get
            {
                return owner;
            }
            set
            {
                // taken out of its parent, an object with the layer "from parent" shows the layer it had there
                if (layerFromParent && owner is IGeoObject parent && !(value is IGeoObject)) layer = parent.Layer;
                owner = value;
            }
        }
        /// <summary>
        /// /// Overrides <see cref="IGeoObject.IsAttributeUsed"/>. The default implementation recursively
        /// calls IsAttributeUsed for all children (if any) and then checks the usage for all
        /// attributes implemented by CADability. No checks are performed for non CADability
        /// attributes. So you can override this method to handle your own attributes and call
        /// the base implementation for CADability attributes.
        /// </summary>
        /// <param name="attribute">attribut to check</param>
        /// <returns>true if used by this GeoObject</returns>
        public virtual bool IsAttributeUsed(object attribute)
        {
            if (attribute == null) return false;
            if (Layer == attribute) return true; // also the layer of the parent, which this object is displayed on
            for (int i = 0; i < NumChildren; ++i)
            {
                if (Child(i).IsAttributeUsed(attribute)) return true;
            }
            if (this is IColorDef && attribute == (this as IColorDef).ColorDef)
            {
                return true;
            }
            if (this is ILineWidth && attribute == (this as ILineWidth).LineWidth)
            {
                return true;
            }
            if (this is ILinePattern && attribute == (this as ILinePattern).LinePattern)
            {
                return true;
            }
            return false;
        }
        /// <summary>
        /// Overrides <see cref="IGeoObject.AttributeChanged"/>. Checks all CADability attributes.
        /// Checking your own attributes is left to your code.
        /// </summary>
        /// <param name="attribute"></param>
        /// <returns></returns>
        public virtual bool AttributeChanged(INamedAttribute attribute)
        {   // wird aufgerufen, wenn die Eigenschaft eine Attributes geändert wurde (also z.B.
            // der RGB Wert von ColorDef oder die Sichtbarkeit eines Layers, nicht wenn
            // z.B. die Eigenschaft "Layer" dieses Objektes geändert wurde.
            if (attribute == Layer) // every GeoObject has a layer, which may be the layer of the parent
            {
                using (new Changing(this, true, true, "AttributeChanged", attribute))
                {
                    return true;
                }
            }
            if (this is IColorDef)
            {
                if (attribute == (this as IColorDef).ColorDef)
                {
                    using (new Changing(this, true, true, "AttributeChanged", attribute))
                    {
                        return true;
                    }
                }
            }
            if (this is ILineWidth)
            {
                if (attribute == (this as ILineWidth).LineWidth)
                {
                    using (new Changing(this, true, true, "AttributeChanged", attribute))
                    {
                        return true;
                    }
                }
            }
            if (this is ILinePattern)
            {
                if (attribute == (this as ILinePattern).LinePattern)
                {
                    using (new Changing(this, true, true, "AttributeChanged", attribute))
                    {
                        return true;
                    }
                }
            }
            for (int i = 0; i < NumChildren; ++i)
            {
                if (Child(i).AttributeChanged(attribute)) return true;
            }

            return false;
        }
        /// <inheritdoc/>
        public abstract void CopyGeometry(IGeoObject ToCopyFrom);
        #region Handling Attributes
        /// <summary>
        /// Implements <see cref="IGeoObject.CopyAttributes"/>. The default implementation handles
        /// all CADability attributes and leaves the handling of non CADability attributes to your code.
        /// </summary>
        /// <param name="ToCopyFrom">GeoObject to copy attribute data from</param>
        public virtual void CopyAttributes(IGeoObject ToCopyFrom)
        {
            if (this == ToCopyFrom) return;
            this.visible = ToCopyFrom.IsVisible; // erst am 20.5.10 zugefügt
            this.style = ToCopyFrom.Style; // am Anfang oder am Ende?
            if (ToCopyFrom is IColorDef)
            {
                IColorDef cdTo = this as IColorDef;
                IColorDef cdFrom = ToCopyFrom as IColorDef;
                if (cdTo != null) cdTo.SetTopLevel(cdFrom.ColorDef, true); // geändert wg: Block mit Solid auflösen, Farben von Faces ändern sich
            }
            if (ToCopyFrom is ILinePattern)
            {
                ILinePattern cdTo = this as ILinePattern;
                ILinePattern cdFrom = ToCopyFrom as ILinePattern;
                if (cdTo != null) cdTo.LinePattern = cdFrom.LinePattern;
            }
            if (ToCopyFrom is ILineWidth)
            {
                ILineWidth cdTo = this as ILineWidth;
                ILineWidth cdFrom = ToCopyFrom as ILineWidth;
                if (cdTo != null) cdTo.LineWidth = cdFrom.LineWidth;
            }
            if (ToCopyFrom is IGeoObjectImpl copyFromImpl && copyFromImpl.layerFromParent)
            {   // a layer "from parent" stays "from parent" in the copy, which shows the layer of the original until it has a parent
                this.Layer = Layer.FromParent;
                layer = ToCopyFrom.Layer;
            }
            else this.Layer = ToCopyFrom.Layer;
            // ob Userdata.Clone hier stehen soll ist nicht ganz klar
            // eigeltich in jedem Clone(), aber von dort aus wird CopyAttributes()
            // aufgerufen, und von wo sonst noch?
            this.UserData.CloneFrom(ToCopyFrom.UserData);
            // erstmal entfernt, da die DEbugId überschrieben wird und das ist blöd zum Debuggen
        }
        private void CollectAttributes(List<INamedAttribute> attributes)
        {
            attributes.Add(Layer);
            if (this is IColorDef)
                attributes.Add((this as IColorDef).ColorDef);
            if (this is ILineWidth)
                attributes.Add((this as ILineWidth).LineWidth);
            if (this is ILinePattern)
                attributes.Add((this as ILinePattern).LinePattern);
            if (this is IHatchStyle)
                attributes.Add((this as IHatchStyle).HatchStyle);
            if (this is IDimensionStyle)
                attributes.Add((this as IDimensionStyle).DimensionStyle);
            if (this is IStyle)
                attributes.Add((this as IStyle).Style);
            if (userAttributes != null)
            {
                foreach (INamedAttribute na in userAttributes.Values)
                    attributes.Add(na);
            }
            for (int i = 0; i < NumChildren; i++)
            {
                if (Child(i) is IGeoObjectImpl) (Child(i) as IGeoObjectImpl).CollectAttributes(attributes);
            }
        }
        /// <summary>
        /// Implements <see cref="IGeoObject.Attributes"/>. Returns a collection af all CADability attributes
        /// used by this GeoObject. Non CADability attributes must be handled by your code.
        /// </summary>
        public INamedAttribute[] Attributes
        {
            get
            {
                //ArrayList attributes = new ArrayList();
                //attributes.Add(layer);
                //if (this is IColorDef)
                //    attributes.Add((this as IColorDef).ColorDef);
                //if (this is ILineWidth)
                //    attributes.Add((this as ILineWidth).LineWidth);
                //if (this is ILinePattern)
                //    attributes.Add((this as ILinePattern).LinePattern);
                //if (this is IHatchStyle)
                //    attributes.Add((this as IHatchStyle).HatchStyle);
                //if (this is IDimensionStyle)
                //    attributes.Add((this as IDimensionStyle).DimensionStyle);
                //if (this is IStyle)
                //    attributes.Add((this as IStyle).Style);
                //if (userAttributes != null)
                //{
                //    foreach (INamedAttribute na in userAttributes)
                //        attributes.Add(na);
                //}
                //return attributes.ToArray(typeof(INamedAttribute)) as INamedAttribute[];

                // NEU: sammelt jetzt auch die Attribute der Kinder
                List<INamedAttribute> attributes = new List<INamedAttribute>();
                CollectAttributes(attributes);
                return attributes.ToArray();
            }
        }
        /// <summary>
        /// The keys of the user defined attributes attached to this object with <see cref="SetNamedAttribute"/> (the
        /// CADability attributes like layer and color are not included); an empty array when there are none. Derived classes
        /// add the keys of attributes of their own, e.g. <see cref="Point"/> adds "PointSymbol".
        /// </summary>
        public virtual string[] CustomAttributeKeys
        {
            get
            {
                if (userAttributes != null && userAttributes.Count > 0)
                {
                    string[] res = new string[userAttributes.Count];
                    userAttributes.Keys.CopyTo(res, 0);
                    return res;
                }
                return new string[0];
            }
        }
        /// <summary>
        /// Implements <see cref="IGeoObject.SetNamedAttribute"/>. The default implementation handles
        /// all CADability attributes and leaves the handling of non CADability attributes to your code.
        /// </summary>
        /// <param name="key">key or typename of attribute to set</param>
        /// <param name="toSet">attribute</param>
        public void SetNamedAttribute(string key, INamedAttribute toSet)
        {
            switch (key)
            {
                case "Layer":
                    this.Layer = toSet as Layer;
                    return;
                case "ColorDef":
                    if (this is IColorDef)
                    {
                        (this as IColorDef).ColorDef = toSet as ColorDef;
                        return;
                    }
                    break;
                case "LineWidth":
                    if (this is ILineWidth)
                    {
                        (this as ILineWidth).LineWidth = toSet as LineWidth;
                        return;
                    }
                    break;

                case "LinePattern":
                    if (this is ILinePattern)
                    {
                        (this as ILinePattern).LinePattern = toSet as LinePattern;
                        return;
                    }
                    break;

                case "HatchStyle":
                    if (this is IHatchStyle)
                    {
                        (this as IHatchStyle).HatchStyle = toSet as HatchStyle;
                        return;
                    }
                    break;

                case "DimensionStyle":
                    if (this is IDimensionStyle)
                    {
                        (this as IDimensionStyle).DimensionStyle = toSet as DimensionStyle;
                        return;
                    }
                    break;
                case "Style":
                    if (this is IStyle)
                    {
                        (this as IStyle).Style = toSet as Style;
                        return;
                    }
                    break;
                default:
                    // wenn z.B. die LineWidth für ein Objekt wie Hatch gesetzt wird, also ein nicht passendes Attribut
                    // dann soll nichts passieren. Nur echte neue Namen für keys sollen gesetzt werden können
                    if (userAttributes == null) userAttributes = new SortedList();
                    userAttributes[key] = toSet;
                    return;
            }
        }
        /// <summary>
        /// Implements <see cref="IGeoObject.GetNamedAttribute"/>. The default implementation handles
        /// all CADability attributes and leaves the handling of non CADability attributes to your code.
        /// </summary>
        /// <param name="key">key or typename of attribute to set</param>
        /// <returns>the named attribute</returns>
        public virtual INamedAttribute GetNamedAttribute(string key)
        {
            switch (key)
            {
                case "Layer":
                    return this.Layer;
                case "ColorDef":
                    if (this is IColorDef)
                        return (this as IColorDef).ColorDef;
                    break;
                case "LineWidth":
                    if (this is ILineWidth)
                        return (this as ILineWidth).LineWidth;
                    break;

                case "LinePattern":
                    if (this is ILinePattern)
                        return (this as ILinePattern).LinePattern;
                    break;

                case "HatchStyle":
                    if (this is IHatchStyle)
                        return (this as IHatchStyle).HatchStyle;
                    break;

                case "DimensionStyle":
                    if (this is IDimensionStyle)
                        return (this as IDimensionStyle).DimensionStyle;
                    break;
                case "Style":
                    if (this is IStyle)
                        return (this as IStyle).Style;
                    break;
            }
            if (userAttributes != null)
                return userAttributes[key] as INamedAttribute;
            return null;
        }
        #endregion
        /// <summary>
        /// Writes the data of this object for the legacy binary serialization (<see cref="System.Runtime.Serialization.ISerializable"/>).
        /// Files are written in the JSON format (<see cref="IJsonSerialize"/>) now; the binary format is still read.
        /// The base implementation saves <see cref="UserData"/>, <see cref="Layer"/> and <see cref="Style"/>; a derived class saves its own data and calls the base implementation.
        /// </summary>
        /// <param name="info">receives the data</param>
        /// <param name="context">the destination of the serialization</param>
        public virtual void GetObjectData(SerializationInfo info, StreamingContext context)
        {
            info.AddValue("UserData", userData);
            info.AddValue("Layer", Layer); // a layer "from parent" is written as the layer it resolves to
            info.AddValue("Style", style);
            info.AddValue("UserAttributes", userAttributes);
            info.AddValue("Actuator", actuator);
        }
        /// <summary>
        /// Should be overridden and return a <see cref="IPropertyEntry"/> derived object
        /// that handles the display and modification of the properties of the IGeoObject derived object.
        /// Default implementation return null.
        /// </summary>
        public virtual IPropertyEntry GetPropertyEntry(IFrame Frame)
        {
            return null;
        }
        /// <summary>
        /// Implements <see cref="IGeoObject.GetAttributeProperties"/>. The default implementation returns
        /// ShowProperties for all CADability attributes.
        /// </summary>
        /// <param name="Frame">the frame of the view</param>
        /// <returns>list of IPropertyEntry</returns>
        public virtual IPropertyEntry[] GetAttributeProperties(IFrame Frame)
        {
            List<IPropertyEntry> res = new List<IPropertyEntry>();
            // zuerst seperator, evtl. durch boolen steuern?
            res.Add(new SeparatorProperty("GeoObject.Attributes"));
            res.Add(new StyleSelectionProperty(this, "StyleSelection", Frame.Project.StyleList));
            res.Add(new LayerSelectionProperty(this, "LayerSelection", Frame.Project.LayerList));
            if (this is IColorDef)
            {
                res.Add(new ColorSelectionProperty(this as IColorDef, "ColorSelection", Frame.Project.ColorList, ColorList.StaticFlags.allowAll));
            }
            if (this is ILineWidth)
            {
                LineWidthSelectionProperty lws = new LineWidthSelectionProperty("LineWidth.Selection", Frame.Project.LineWidthList, this as ILineWidth, false);
                res.Add(lws);
            }
            if (this is ILinePattern)
            {
                LinePatternSelectionProperty lws = new LinePatternSelectionProperty("LinePatternSelection", Frame.Project.LinePatternList, this as ILinePattern, false);
                res.Add(lws);
            }
            if (userAttributes != null)
            {
                foreach (DictionaryEntry de in userAttributes)
                {
                    IPropertyEntry sp = (de.Value as INamedAttribute).GetSelectionProperty(de.Key as string, Frame.Project, new GeoObjectList(this));
                    if (sp != null) res.Add(sp);
                }
            }
            if (userData != null)
            {
                string[] entries = userData.AllItems;
                for (int i = 0; i < entries.Length; ++i)
                {
                    object data = userData[entries[i]];
                    if (data is IPropertyEntry)
                    {
                        res.Add(data as IPropertyEntry);
                    }
                }
            }
            return res.ToArray();
        }
        /// <inheritdoc/>
        public abstract BoundingBox GetBoundingBox();
        /// <summary>
        /// Implements <see cref="IGeoObject.UpdateAttributes"/> for all CADability attributes.
        /// Non CADability attributes are not handled and must be handled if there are any.
        /// </summary>
        /// <param name="alc"></param>
        public virtual void UpdateAttributes(IAttributeListContainer alc)
        {
            // ein Objekt soll sich den Attributen in den Listen anpassen.
            // das braucht man z.B. wenn es per DragAndDrop aus einem anderen Zusammenhang kommt
            // oder wenn ein Modell dem projekt zugefügt wird.
            // Die Listen werden gleichzeitig ggf. erweitert, wenn ein Attribut sich nicht darin befindet
            // ACHTUNG: die Listen können hinterher inkonsistent sein in dem Sinn, dass ein
            // Style sich auf ein Layer bezieht, welches nicht in der Liste ist
            // es muss sich also noch auf AttributeListContainer.UpdateLists bezogen werden
            if (style != null)
            {
                Style st = alc.StyleList.Find(style.Name);
                if (st == null)
                {
                    st = (Style)style.Clone();
                    alc.StyleList.Add(st);
                }
                style = st;
            }
            if (layer != null)
            {
                Layer l = alc.LayerList.Find(layer.Name);
                if (l == null)
                {
                    l = layer.Clone();
                    alc.LayerList.Add(l);
                }
                if (layerFromParent) layer = l; // only the fallback, the layer still comes from the parent
                else this.Layer = l;
            }
            IColorDef icolorDef = this as IColorDef;
            if (icolorDef != null && icolorDef.ColorDef != null)
            {
                ColorDef c = alc.ColorList.Find(icolorDef.ColorDef.Name);
                if (c == null)
                {
                    c = icolorDef.ColorDef.Clone();
                    alc.ColorList.Add(c);
                }
                // icolorDef.ColorDef = c; dabei gibt es bei Import von step files fehler, deshalb folgendes:
                icolorDef.SetTopLevel(c);
            }
            ILineWidth iLineWidth = this as ILineWidth;
            if (iLineWidth != null && iLineWidth.LineWidth != null)
            {
                LineWidth c = alc.LineWidthList.Find(iLineWidth.LineWidth.Name);
                if (c == null)
                {
                    c = iLineWidth.LineWidth.Clone();
                    alc.LineWidthList.Add(c);
                }
                iLineWidth.LineWidth = c;
            }
            ILinePattern iLinePattern = this as ILinePattern;
            if (iLinePattern != null && iLinePattern.LinePattern != null)
            {
                LinePattern c = alc.LinePatternList.Find(iLinePattern.LinePattern.Name);
                if (c == null)
                {
                    c = iLinePattern.LinePattern.Clone();
                    alc.LinePatternList.Add(c);
                }
                iLinePattern.LinePattern = c;
            }
            IHatchStyle iHatchStyle = this as IHatchStyle;
            if (iHatchStyle != null && iHatchStyle.HatchStyle != null)
            {
                HatchStyle c = alc.HatchStyleList.Find(iHatchStyle.HatchStyle.Name);
                if (c == null)
                {
                    c = iHatchStyle.HatchStyle.Clone();
                    alc.HatchStyleList.Add(c);
                }
                iHatchStyle.HatchStyle = c;
            }
            IDimensionStyle iDimensionStyle = this as IDimensionStyle;
            if (iDimensionStyle != null && iDimensionStyle.DimensionStyle != null)
            {
                DimensionStyle c = alc.DimensionStyleList.Find(iDimensionStyle.DimensionStyle.Name);
                if (c == null)
                {
                    c = iDimensionStyle.DimensionStyle.Clone();
                    alc.DimensionStyleList.Add(c);
                }
                iDimensionStyle.DimensionStyle = c;
            }
            if (this is Block)
            {
                Block blk = this as Block;
                for (int i = 0; i < blk.Count; ++i)
                {
                    blk.Child(i).UpdateAttributes(alc);
                }
            }
            if (this is BlockRef)
            {   // das muss aufgerufen werden, wenn z.B. ein Modell zum Projekt hinzugefügt
                // wird und dieses Modell enthält BlockRef Objekte.
                // Leider wird es dabei zu oft aufgerufen, wenn es nämlich mehrere Instanzen
                // des selben Blockrefs enthält.
                // Alternativ dazu könnte man in solchen Fällen zuerst eine Liste aller verwendeten
                // BlockRefs erzeugen und dann diesen mechanismus für jeden Blockref genau einmal
                // aufrufen (und natürlich diese Implementierung hier abklemmen)
                (this as BlockRef).ReferencedBlock.UpdateAttributes(alc);
            }
            if (this is Solid)
            {
                foreach (Shell sh in (this as Solid).Shells)
                {
                    sh.UpdateAttributes(alc);
                }
            }
            if (this is Shell || this is Face)
            {
                ++isChanging; // the edge curves only take the attributes of the lists, this is not reported (see ReportingOwnerOfEdge)
                try
                {
                    if (this is Shell)
                    {
                        foreach (Face fc in (this as Shell).Faces)
                        {
                            fc.UpdateAttributes(alc);
                        }
                    }
                    if (this is Face)
                    {
                        foreach (Edge edge in (this as Face).AllEdges)
                        {
                            if (edge.Curve3D != null)
                            {   // Leider werden so alle Kanten zweimal durch die Mühle geschickt, wenn sie von einem Solid oder Shell komme
                                // wir bräuchten noch einen Parameter um das zu vermeiden
                                edge.Curve3D.UpdateAttributes(alc);
                            }
                        }
                    }
                }
                finally
                {
                    --isChanging;
                }
            }
        }
        private UserData userData;
        /// <summary>
        /// Fully implements <see cref="IGeoObject.UserData"/>. No need to override.
        /// </summary>
        public virtual UserData UserData { get { return userData; } }
        /// <summary>
        /// depreciated
        /// </summary>
        protected bool isModifyingWithMouse;
        /// <summary>
        /// depreciated
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="propertyName"></param>
        /// <param name="startModify"></param>
        /// <returns></returns>
        public virtual bool ModifyWithMouse(object sender, string propertyName, bool startModify)
        {   // mit WillChange zeigt das Objekt an, dass es mit der Maus verändert werden wird
            // mit DidChange, dass die Mausänderung zuende ist.
            // Leider kommen jetzt danach mehrere Paare FireWillChange/FireDidChange, so dass also
            // FireWillChange zweimal hintereinander kommt.
            // Jetzt erstmal die beiden FireWillChange/FireDidChange auskommentiert. Die Variable
            // isModifyingWithMouse sollte den anderen GeoObjectChangeEvent events mitgegeben werden, so
            // dass der erste WillChange isModifyingWithMouse==true hat, der letzte DidChange hat
            // isModifyingWithMouse==false. Damit müsste Undo zurechkommen
            isModifyingWithMouse = startModify;
            if (startModify)
            {
                // FireWillChange(new GeoObjectChangeEvent(GeoObjectChangeEvent.tChangeType.ModifyWithMouse));
            }
            else
            {
                // FireDidChange(new GeoObjectChangeEvent(GeoObjectChangeEvent.tChangeType.ModifyWithMouse));
            }
            return true; // Rückgabewert z.Z. noch ohne Bedeutung
        }
        /// <summary>
        /// Asks the object to add its snap points (end points, centres, intersections...) of the kinds that
        /// <paramref name="spf"/> asks for. The default implementation adds none; objects with geometry override it.
        /// </summary>
        /// <param name="spf">definition and collection of the snap points</param>
        public virtual void FindSnapPoint(SnapPointFinder spf)
        {
        }
        /// <summary>
        /// Default implementation of IGeoObject.HasValidData. Returns true.
        /// Override if the derived object can decide itself.
        /// </summary>
        /// <returns>true</returns>
        public virtual bool HasValidData() { return true; }
        /// <summary>
        /// Returns a textual description of the GeoObject. Mainly used for debugging purposes
        /// </summary>
        public virtual string Description
        {
            get
            {
                return this.ToString();
            }
        }
        /// <inheritdoc/>
        public abstract void PaintTo3D(IPaintTo3D paintTo3D);
        /// <summary>
        /// Called before <see cref="PaintTo3D"/> is called, should implement the time consuming work for the display (like calculationg the triangulation
        /// of Faces or Polylines of Curves). Not normally used by user code.
        /// </summary>
        /// <param name="precision">Required precision</param>
        public abstract void PrepareDisplayList(double precision);
        /// <summary>
        /// Called before <see cref="PaintTo3D"/>, outside of the display list that collects what PaintTo3D paints.
        /// Override it for work that must not go into that list, e.g. painting that needs a display list of its own.
        /// The default implementation does nothing.
        /// </summary>
        /// <param name="paintTo3D">the paint interface of the view</param>
        public virtual void PrePaintTo3D(IPaintTo3D paintTo3D)
        {
        }
        //private Dictionary<IPaintTo3D, IPaintTo3DList> paintFacesCache;
        //private Dictionary<IPaintTo3D, IPaintTo3DList> paintCurvesCache;
        private int PushParentSelectionIndex(IPaintTo3D paintTo3D)
        {
            if (owner is Block)
            {
                int n = (owner as Block).PushParentSelectionIndex(paintTo3D);
                return n + 1;
            }
            else if (owner is BlockRef)
            {
                int n = (owner as BlockRef).PushParentSelectionIndex(paintTo3D);
                return n + 1;
            }
            else
                return 0;
        }
        /// <summary>
        /// Adds this object as a whole to the display lists, in the category of its layer. Suitable for simple objects like
        /// curves and text; composite objects (solids, shells, blocks) override it and add their parts by category.
        /// </summary>
        /// <param name="paintTo3D">the paint interface of the view</param>
        /// <param name="lists">the display lists to add to</param>
        public virtual void PaintTo3DList(IPaintTo3D paintTo3D, ICategorizedDisplayLists lists)
        {   // muss von komplexen Objekten überschrieben werden, hier nur für linienartige
            PrePaintTo3D(paintTo3D);
            lists.Add(Layer, false, true, this);
        }
        //public IPaintTo3DList GetDisplayList(IPaintTo3D paintTo3D)
        //{
        //    if (paintTo3D.SelectMode)
        //    {
        //        PrePaintTo3D(paintTo3D);
        //        paintTo3D.OpenList();
        //        PaintTo3D(paintTo3D); // die Objekte dürfen im SelectMode keine Farben einstellen
        //        return paintTo3D.CloseList();
        //    }
        //    if (paintTo3D.PaintSurfaces)
        //    {
        //        IPaintTo3DList list;
        //        if (!paintFacesCache.TryGetValue(paintTo3D, out list))
        //        {
        //            PrePaintTo3D(paintTo3D);
        //            paintTo3D.OpenList();
        //            int npop = PushParentSelectionIndex(paintTo3D);
        //            PaintTo3D(paintTo3D);
        //            for (int i = 0; i < npop; ++i) paintTo3D.PopSelectionIndex();
        //            list = (paintTo3D.CloseList());
        //            paintFacesCache[paintTo3D] = list;
        //        }
        //        return list;
        //    }
        //    if (paintTo3D.PaintEdges)
        //    {
        //        IPaintTo3DList list;
        //        if (!paintCurvesCache.TryGetValue(paintTo3D, out list))
        //        {
        //            PrePaintTo3D(paintTo3D);
        //            paintTo3D.OpenList();
        //            int npop = PushParentSelectionIndex(paintTo3D);
        //            PaintTo3D(paintTo3D);
        //            for (int i = 0; i < npop; ++i) paintTo3D.PopSelectionIndex();
        //            list = (paintTo3D.CloseList());
        //            paintCurvesCache[paintTo3D] = list;
        //        }
        //        return list;
        //    }
        //    return null; // kommt nicht vor
        //}
        /// <summary>
        /// Returns the preferred style for this objects, see <see cref="Style.EDefaultFor"/>.
        /// </summary>
        public virtual Style.EDefaultFor PreferredStyle
        {
            get
            {
                return (Style.EDefaultFor)0;
            }
        }
        /// <inheritdoc/>
        public abstract BoundingRect GetExtent(Projection projection, ExtentPrecision extentPrecision);
        /// <inheritdoc/>
        public abstract IQuadTreeInsertableZ GetQuadTreeItem(Projection projection, ExtentPrecision extentPrecision);
        /// <summary>
        /// Returns an array of objects owned by this object. E.g. a face is owned by a shell.
        /// </summary>
        public virtual IGeoObject[] OwnedItems
        {
            get
            {
                return null;
            }
        }
        /// <summary>
        /// Reads or writes the visible flag. Invisible objects ar not displayed.
        /// </summary>
        public virtual bool IsVisible
        {
            get
            {
                return visible;
            }
            set
            {
                using (new ChangingAttribute(this, "Visible", visible))
                {
                    visible = value;
                }
            }
        }
        /// <summary>
        /// Sets the provided layer and color to this object and propagates these attributes to the owned objects.
        /// Only missing attributes are set: a color that is null or "from parent", and a layer that is null or, for an
        /// object that is not owned by another GeoObject, <see cref="CADability.Attribute.Layer.FromParent"/>.
        /// </summary>
        /// <param name="layer">Layer to set</param>
        /// <param name="colorDef">Color to set</param>
        public virtual void PropagateAttributes(Layer layer, ColorDef colorDef)
        {
            if (this is IColorDef && colorDef != null)
            {
                if ((this as IColorDef).ColorDef == null || (this as IColorDef).ColorDef.Source == ColorDef.ColorSource.fromParent)
                {
                    (this as IColorDef).ColorDef = colorDef;
                }
                colorDef = (this as IColorDef).ColorDef; // wozu ?? für die ChildObjekte (s.u.) !!
            }
            if (layerFromParent)
            {
                // The layer of the parent (Layer.FromParent): an object that still has a parent shows that layer
                // already and keeps following it. An object without one, like the copy that Decompose takes out of
                // a block, gets the layer as its own.
                if (!(owner is IGeoObject))
                {
                    this.layer = layer;
                    layerFromParent = false;
                }
            }
            else if (this.layer == null) this.layer = layer;
            layer = Layer; // pass it on to the owned objects
            IGeoObject[] ownedItems = OwnedItems;
            if (ownedItems != null)
            {
                for (int i = 0; i < ownedItems.Length; ++i)
                {
                    ownedItems[i].PropagateAttributes(layer, colorDef);
                }
            }
        }
        /// <summary>
        /// Decomposes the object into simpler objects, see <see cref="IGeoObject.Decompose"/>. The default implementation
        /// returns null: the object cannot be decomposed.
        /// </summary>
        /// <returns>the parts, or null</returns>
        public virtual GeoObjectList Decompose()
        {
            return null;
        }
        /// <summary>
        /// Sets or gets the drive assiziated with this GeoObject
        /// </summary>
        public virtual IDrive Actuator
        {
            get { return actuator; }
            set
            {
                using (new ChangingAttribute(this, "IGeoObject.Actuator", actuator))
                {
                    actuator = value;
                    if (actuator != null && !actuator.MovedObjects.Contains(this))
                    {
                        actuator.MovedObjects.Add(this);
                    }
                }
            }
        }

        //{   // muss eliminiert werden und bei den Objekten implementiert werden
        //    // keine I2DRepresentation mehr!
        //    GDIResources gdi = new GDIResources();
        //    gdi.DisplayMode = GDIResources.EDisplayMode.normal;
        //    I2DRepresentation[] rep = this.Get2DRepresentation(projection, gdi);
        //    IQuadTreeInsertable []res = new IQuadTreeInsertable[rep.Length];
        //    return new QuadTreeGeoObject(this, rep);
        //}

        /// <summary>
        /// Helper for the implementation of <see cref="IColorDef.ColorDef"/>: sets the colour and raises the
        /// <see cref="WillChangeEvent"/> and <see cref="DidChangeEvent"/> events, so that the change is displayed and can be undone.
        /// </summary>
        /// <param name="color">reference to the field that holds the colour</param>
        /// <param name="c">the new colour; null is ignored</param>
        protected void SetColorDef(ref ColorDef color, ColorDef c)
        {
            if (c == null) return;
            using (new ChangingAttribute(this, "ColorDef", color))
            {
                switch (c.Source)
                {
                    /*	case ColorDef.ColorSource.fromLayer:
                            if( layer == null)
                                color = ColorDef.CDfromLayer;
                            else
                                color = layer.GetCDfromLayer();
                            break;
                    */
                    case ColorDef.ColorSource.fromParent:
                        if (owner == null)
                            color = ColorDef.CDfromParent;
                        else
                        {
                            Block bl = owner as Block;
                            if (bl != null) color = bl.GetCDfromParent();
                        }
                        break;
                    default:
                        color = c;
                        break;

                }
            }
        }
        /// <summary>
        /// The color an object has to keep when <paramref name="colorDef"/> is set: a color "from
        /// parent", typically <see cref="ColorDef.CDfromParent"/>, becomes the CDfromParent of the
        /// <see cref="Block"/> that owns this object, which carries the color of that block. Any
        /// other color is returned unchanged. The <see cref="IColorDef.ColorDef"/> setters use this,
        /// so that setting <see cref="ColorDef.CDfromParent"/> on an object that already belongs to a
        /// block has the same effect as adding the object to the block with that color.
        /// </summary>
        private protected ColorDef ColorDefForOwner(ColorDef colorDef)
        {
            if (colorDef != null && colorDef.Source == ColorDef.ColorSource.fromParent && owner is Block block)
                return block.GetCDfromParent();
            return colorDef;
        }
        /// <summary>
        /// Fully implements <see cref="ILayer.Layer"/>. Stores the layer in a private member.
        /// Setting raises the <see cref="WillChangeEvent"/> and <see cref="DidChangeEvent"/>.
        /// <para>Setting <see cref="CADability.Attribute.Layer.FromParent"/> makes the layer of this object follow the
        /// layer of the object that owns it, typically the <see cref="Block"/> it belongs to (like layer "0" inside a
        /// block in AutoCAD): the getter then returns the layer of that owner, which may in turn come from its owner.
        /// While the object is not owned by another GeoObject, the getter returns null, or, for an object taken or
        /// copied out of a block (<see cref="Block.Remove(int)"/>, <see cref="IGeoObject.Clone"/>, a file or the
        /// clipboard), the layer it had there. It never returns the placeholder itself; <see cref="IsLayerFromParent"/> tells whether the layer comes
        /// from the parent. Setting any other layer (or null) ends this.</para>
        /// </summary>
        public virtual Layer Layer
        {
            get => layerFromParent && owner is IGeoObject parent ? parent.Layer : layer;
            set
            {
                // undo restores "from parent" through the placeholder, not the layer it resolved to
                using (ChangingAttribute.Create(this, LayerOrFromParent))
                {
                    layerFromParent = ReferenceEquals(value, Layer.FromParent);
                    layer = layerFromParent ? null : value;
                }
            }
        }
        /// <summary>
        /// True when the layer of this object is "from parent": <see cref="CADability.Attribute.Layer.FromParent"/> was
        /// set as its <see cref="Layer"/>, and <see cref="Layer"/> returns the layer of the object that owns this object
        /// (see there). A DXF or DWG import sets this for the contents of a block that are on layer "0".
        /// </summary>
        public bool IsLayerFromParent => layerFromParent;
        /// <summary>
        /// What to set as the <see cref="Layer"/> of another object to give it the layer setting of this one:
        /// <see cref="CADability.Attribute.Layer.FromParent"/> when the layer comes from the parent, the layer otherwise.
        /// </summary>
        internal Layer LayerOrFromParent => layerFromParent ? Layer.FromParent : layer;
        /// <summary>
        /// Fully implements <see cref="IStyle.Style"/>. Stores the style in a private member.
        /// Setting raises the <see cref="WillChangeEvent"/> and <see cref="DidChangeEvent"/>.
        /// </summary>
        public virtual Style Style
        {
            get => style;
            set
            {
                using (ChangingAttribute.Create(this, style))
                {
                    style = value;
                    if (style != null) style.Apply(this); // diese senden eingeschachtelte Changings
                }
            }
        }
        /// <summary>
        /// Returns true, if the setting of the style of this object is identical to the
        /// setting of the individual attributes, false otherwise
        /// </summary>
        public bool StyleIsValid
        {
            get
            {
                if (style == null) return false;
                return style.Check(this);
            }
        }
        #region IOctTreeInsertable members
        /// <inheritdoc/>
        public abstract BoundingBox GetExtent(double precision);
        /// <inheritdoc/>
        public abstract bool HitTest(ref BoundingBox cube, double precision);
        /// <inheritdoc/>
        public abstract bool HitTest(Projection projection, BoundingRect rect, bool onlyInside);
        /// <inheritdoc/>
        public abstract bool HitTest(Projection.PickArea area, bool onlyInside);
        /// <inheritdoc/>
        public abstract double Position(GeoPoint fromHere, GeoVector direction, double precision);
        #endregion
        #region Static Helper
        /// <summary>
        /// Returns the bounding rectangle of the GeoObject with respect to a specified projection
        /// </summary>
        /// <param name="go">the GeoObject</param>
        /// <param name="projection">the projection</param>
        /// <param name="regardLineWidth">regard line with</param>
        /// <returns>the bounding rectangle</returns>
        public static BoundingRect GetExtent(IGeoObject go, Projection projection, bool regardLineWidth)
        {
            return go.GetExtent(projection, ExtentPrecision.Raw);
        }
        /// <summary>
        /// Checks whether the GeoObject is owned by a <see cref="BlockRef"/> object.
        /// </summary>
        /// <param name="toTest"></param>
        /// <returns></returns>
        public static bool IsOwnedByBlockRef(IGeoObject toTest)
        {
            IGeoObjectOwner res = toTest.Owner;
            if (res is BlockRef) return true;
            if (res is IGeoObject) return IsOwnedByBlockRef(res as IGeoObject);
            return false;
        }
        /// <summary>
        /// Wraps a change of an entry of the <see cref="UserData"/> of <paramref name="involved"/>: the returned object
        /// raises <see cref="WillChangeEvent"/> at once and <see cref="DidChangeEvent"/> when it is disposed, both as a change
        /// of an attribute only (<see cref="GeoObjectChange.OnlyAttributeChanged"/>) and without an undo step.
        /// <paramref name="key"/> and <paramref name="oldValue"/> are not evaluated yet, so the change cannot be undone.
        /// </summary>
        /// <param name="involved">the object whose user data changes; must be an <see cref="IGeoObjectImpl"/></param>
        /// <param name="key">the key of the user data entry that changes</param>
        /// <param name="oldValue">the value of the entry before the change</param>
        /// <returns>the object to dispose when the change is done</returns>
        public static IDisposable ChangingUserData(IGeoObject involved, string key, object oldValue)
        {   // das macht noch kein Undo bei Userdata, das muss noch implementiert werden
            Changing res = new Changing(involved as IGeoObjectImpl, false, true);
            return res;
        }
        /// <summary>
        /// Same as <see cref="ChangingUserData(IGeoObject, string, object)"/>, but <paramref name="onlyAttribute"/> decides
        /// whether the change is reported as a change of an attribute only or as a change of the geometry.
        /// </summary>
        /// <param name="involved">the object whose user data changes; must be an <see cref="IGeoObjectImpl"/></param>
        /// <param name="key">the key of the user data entry that changes</param>
        /// <param name="oldValue">the value of the entry before the change</param>
        /// <param name="onlyAttribute">true to report the change with <see cref="GeoObjectChange.OnlyAttributeChanged"/> set,
        /// false to report it as a change of the geometry</param>
        /// <returns>the object to dispose when the change is done</returns>
        public static IDisposable ChangingUserData(IGeoObject involved, string key, object oldValue, bool onlyAttribute)
        {   // das macht noch kein Undo bei Userdata, das muss noch implementiert werden
            Changing res = new Changing(involved as IGeoObjectImpl, false, onlyAttribute);
            return res;
        }
        #endregion
        #region ICloneable Members

        object ICloneable.Clone()
        {
            return this.Clone();
        }

        #endregion
        int IComparable.CompareTo(object obj)
        {
            if (obj is IGeoObjectImpl) return (obj as IGeoObjectImpl).uniqueId.CompareTo(uniqueId);
            return 0;
        }
        /// <summary>
        /// Handler for <see cref="GetAdditionalContextMenuEvent"/>.
        /// </summary>
        /// <param name="sender">the object whose context menu is being built</param>
        /// <returns>the id of a menu definition in the menu resources whose items are appended to the context menu, or null
        /// or an empty string for none</returns>
        public delegate string GetAdditionalContextMenuDelegate(IGeoObject sender);
        /// <summary>
        /// Raised for any GeoObject when the context menu of its entry in the property grid is built. An application can
        /// return the id of a menu definition of its own to add commands for the object; the items are loaded with
        /// <see cref="MenuResource.LoadMenuDefinition(string, bool, ICommandHandler)"/> and appended to the menu. The event
        /// is static, so one handler serves all objects.
        /// </summary>
        public static event GetAdditionalContextMenuDelegate GetAdditionalContextMenuEvent;
        internal virtual void GetAdditionalContextMenu(IPropertyEntry sender, IFrame frame, List<MenuWithHandler> toManipulate)
        {
            if (GetAdditionalContextMenuEvent != null)
            {
                string menuId = GetAdditionalContextMenuEvent(this);
                if (menuId != null && menuId.Length > 0)
                {
                    frame.ContextMenuSource = sender as IPropertyEntry;
                    MenuWithHandler menuWithHandler = new MenuWithHandler();
                    menuWithHandler.ID = menuId;
                    MenuWithHandler[] items = MenuResource.LoadMenuDefinition(menuId, false, frame.CommandHandler);
                    toManipulate.AddRange(items);
                    // still need to implement functionality of: MenuResource.AppendContextMenu(toManipulate, menuId, frame.CommandHandler, true);
                }
            }
        }
#if DEBUG
#endif

        BoundingBox IFeedBack.GetExtent()
        {
            return this.GetExtent(1.0);
        }

        /// <summary>
        /// Writes the data of this base class (user data, layer, style, user attributes and actuator) for the JSON
        /// serialization (<see cref="IJsonSerialize"/>). Derived classes override it, call the base implementation and add
        /// their own properties.
        /// </summary>
        /// <param name="data">receives the data</param>
        public virtual void GetObjectData(IJsonWriteData data)
        {
            data.AddProperty("UserData", userData);
            // A layer "from parent" is written together with the layer it resolves to: a CADability that does not know
            // "LayerFromParent" (before 2.1) then reads the object on that layer, as the DXF import left it there.
            Layer toWrite = Layer;
            if (toWrite != null) data.AddProperty("Layer", toWrite);
            if (layerFromParent) data.AddProperty("LayerFromParent", true);
            if (style != null) data.AddProperty("Style", style);
            if (userAttributes != null) data.AddProperty("UserAttributes", userAttributes);
            if (actuator != null) data.AddProperty("Actuator", actuator);
        }


        /// <summary>
        /// Reads the data written by <see cref="GetObjectData(IJsonWriteData)"/> back from the JSON serialization. Derived
        /// classes override it, call the base implementation and read their own properties. Objects referenced by the data
        /// may still be incomplete at this time, see <see cref="IJsonSerializeDone"/>.
        /// </summary>
        /// <param name="data">provides the data</param>
        public virtual void SetObjectData(IJsonReadData data)
        {
            // never null: a type that did not write its base attributes before (HelicalCurve until 1.5.0) has no
            // "UserData" in older files, and the empty UserData of the constructor must not be replaced by null then
            userData = data.GetPropertyOrDefault<UserData>("UserData") ?? new UserData();
            layer = data.GetPropertyOrDefault<Layer>("Layer");
            layerFromParent = data.GetPropertyOrDefault<bool>("LayerFromParent"); // layer is only the fallback then
            style = data.GetPropertyOrDefault<Style>("Style");
            userAttributes = data.GetPropertyOrDefault<SortedList>("UserAttributes");
            actuator = data.GetPropertyOrDefault<IDrive>("Actuator");
        }

#if DEBUG
        internal DebuggerContainer Debug
        {
            get
            {
                DebuggerContainer dc = new DebuggerContainer();
                dc.Add(this);
                return dc;
            }
        }
        public bool IsDebug
        {
            get
            {
                return UserData.Contains("DebugFlag");
            }
        }
#endif
    }
    /// <summary>
    /// Handler for <see cref="IGeoObjectShowProperty.CreateContextMenuEvent"/>.
    /// </summary>
    /// <param name="sender">the property entry whose context menu is being built; <see cref="IGeoObjectShowProperty.GetGeoObject"/>
    /// gives the object it shows</param>
    /// <param name="toManipulate">the items of the context menu so far; the handler may add, remove or reorder items</param>
    public delegate void CreateContextMenuDelegate(IGeoObjectShowProperty sender, List<MenuWithHandler> toManipulate);


    /// <summary>
    /// Implemented by the property entries that show a GeoObject in the property grid, i.e. the entries returned by
    /// <see cref="IGeoObject.GetPropertyEntry"/> (e.g. <see cref="ShowPropertyText"/> or <see cref="ShowPropertyPicture"/>).
    /// It lets the <see cref="Actions.SelectObjectsAction"/> find the object an entry stands for and the id of the
    /// object's context menu, and lets an application modify the context menu of the entry.
    /// </summary>
    public interface IGeoObjectShowProperty
    {
        /// <summary>
        /// Raised when the context menu of this entry is built, after the default items of the object have been loaded. The
        /// handler gets the list of items and may add, remove or reorder them.
        /// </summary>
        event CreateContextMenuDelegate CreateContextMenuEvent;
        /// <summary>
        /// Returns the GeoObject this property entry shows.
        /// </summary>
        /// <returns>the object shown by this entry</returns>
        IGeoObject GetGeoObject();
        /// <summary>
        /// Returns the id of the menu definition in the menu resources (e.g. "MenuId.Object.Text") whose items form the
        /// context menu of the object. The <see cref="Actions.SelectObjectsAction"/> uses it to offer the menu of a single
        /// selected object within the context menu of the selection.
        /// </summary>
        /// <returns>the menu id, or null when the object has no menu of its own</returns>
        string GetContextMenuId();
    }
}
