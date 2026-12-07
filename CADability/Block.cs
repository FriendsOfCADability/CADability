using CADability.Attribute;
using CADability.UserInterface;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.Serialization;


namespace CADability.GeoObject
{

    /// <summary>
    /// A block as a geometric object: a collection of several <see cref="IGeoObject"/>s which is handled as a single object.
    /// The block owns its children (it is their <see cref="IGeoObjectOwner"/>); cloning the block creates copies of the children.
    /// A block has a reference point (<see cref="RefPoint"/>), which serves as the base point when the block is placed or moved,
    /// and may carry a name. Modifying the block modifies all contained objects.
    /// </summary>
    [Serializable()]
    public class Block : IGeoObjectImpl, IColorDef, ISerializable, IGeoObjectOwner, IDeserializationCallback, IExportStep, IJsonSerialize, IJsonSerializeDone
    {
        private GeoPoint refPoint;
        /// <summary>
        /// The objects contained in this block, in drawing order. This is the internal state of the block: derived classes
        /// such as <see cref="Hatch"/> may read and modify it directly, everyone else uses <see cref="Add(IGeoObject)"/>,
        /// <see cref="Remove(int)"/>, <see cref="Item"/> and <see cref="Children"/>, which keep the owner and the change
        /// events of the objects consistent.
        /// </summary>
        protected GeoObjectList containedObjects;
        private string name;
        private ColorDef CDfromParent;
        private ColorDef colorDef;
        #region polymorph construction
        /// <summary>
        /// Signature of the factory method that <see cref="Construct"/> calls when one is registered in <see cref="Constructor"/>.
        /// </summary>
        /// <returns>A new <see cref="Block"/> or an object of a class derived from Block</returns>
        public delegate Block ConstructionDelegate();
        /// <summary>
        /// Optional factory for blocks: when set, <see cref="Construct"/> calls this delegate instead of creating a plain
        /// <see cref="Block"/>, so that every block CADability creates (when importing a file, grouping objects etc.) is an
        /// instance of your derived class. Null by default.
        /// </summary>
        public static ConstructionDelegate Constructor;
        /// <summary>
        /// Creates a new, empty block. This is the only public way to create a block, the constructor is protected. If a
        /// <see cref="Constructor"/> is registered, the block is created by that delegate, otherwise a plain <see cref="Block"/>
        /// is returned. Fill it with <see cref="Add(IGeoObject)"/>, <see cref="Add(GeoObjectList)"/> or <see cref="Set"/>.
        /// </summary>
        /// <returns>The new block, which contains no objects yet</returns>
        public static Block Construct()
        {
            if (Constructor != null) return Constructor();
            return new Block();
        }
        internal static Block ConstructInternal()
        {
            return new Block();
        }
        #endregion
        /// <summary>
        /// Creates an empty block. Protected so that blocks are created via <see cref="Construct"/>; derived classes call it
        /// from their own constructors.
        /// </summary>
        protected Block() // wird gebraucht wg. BlockRef Paint
        {
            containedObjects = new GeoObjectList();
            CDfromParent = ColorDef.CDfromParent.Clone();
        }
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
        /// <inheritdoc/>
        public override void Modify(ModOp m)
        {
            using (new Changing(this, "ModifyInverse", m))
            {
                containedObjects.Modify(m);
                refPoint = m * refPoint;
            }
        }
        /// <summary>
        /// Overrides <see cref="IGeoObjectImpl.Clone"/>. Returns a new Block, that contains clones of the
        /// children of this Block. An <see cref="IGeoObject"/> cannot be contained by two different block 
        /// objects, because there may be only one owner (see also <see cref="IGeoObject.Owner"/>).
        /// </summary>
        /// <returns></returns>
        public override IGeoObject Clone()
        {
            lock (this)
            {
                Block result = Construct();
                result.refPoint = refPoint; // nicht auf die Property, denn die verwendet den Changing Mechanismus, der auf ein Clone() führt
                result.name = name;
                foreach (IGeoObject go in containedObjects)
                    result.AddNoNotification(go.Clone());
                result.CopyAttributes(this);
                return result;
            }
        }
        /// <inheritdoc/>
        public override IGeoObject Child(int Index)
        {
            return Item(Index);
        }
        /// <summary>
        /// Yields a copy of the list of contained geoobjects. Removing objects from that list
        /// doesn't remove the objects from the Block.
        /// </summary>
        public GeoObjectList Children
        {
            get
            {
                return new GeoObjectList(containedObjects);
            }
        }
        /// <inheritdoc/>
        public override void CopyGeometry(IGeoObject ToCopyFrom)
        {
            using (new Changing(this, "CopyGeometry", this)) // TODO: stimmt so nicht, wg. Undo noch überlegen!
            {
                lock (this)
                {
                    Block CopyFromBlock = (Block)ToCopyFrom;
                    refPoint = CopyFromBlock.RefPoint;
                    for (int i = 0; i < CopyFromBlock.Count; ++i)
                    {
                        containedObjects[i].CopyGeometry(CopyFromBlock.Item(i));
                    }
                }
            }
        }
        /// <inheritdoc/>
        public override BoundingCube GetBoundingCube()
        {
            BoundingCube res = BoundingCube.EmptyBoundingCube;
            // lock (this)
            {
                for (int i = 0; i < containedObjects.Count; ++i)
                {
                    res.MinMax(containedObjects[i].GetBoundingCube());
                }
            }
            return res;
        }
        /// <inheritdoc/>
        public override GeoObjectList Decompose()
        {
            GeoObjectList res = this.Children.CloneObjects();
            for (int i = 0; i < res.Count; i++)
            {
                res[i].PropagateAttributes(this.Layer, this.colorDef);
            }
            return res;
        }
        /// <inheritdoc/>
        public override string Description
        {
            get
            {
                return StringTable.GetString("Block.Description");
            }
        }
        /// <inheritdoc/>
        public override void FindSnapPoint(SnapPointFinder spf)
        {
            lock (this)
            {
                foreach (IGeoObject go in containedObjects)
                {
                    go.FindSnapPoint(spf);
                }
            }
        }
        /// <inheritdoc/>
        public override bool HasChildren()
        {
            return containedObjects.Count > 0;
        }
        /// <summary>
        /// The reference point of the block in world coordinates: the base point that is used when the block is placed or
        /// inserted via a <see cref="BlockRef"/>. <see cref="Modify"/> transforms it together with the contained objects.
        /// Setting it only moves the reference point, not the contained objects; the change raises the change events and is undoable.
        /// </summary>
        public GeoPoint RefPoint
        {
            get
            {
                return refPoint;
            }
            set
            {
                using (new Changing(this, "RefPoint"))
                {
                    refPoint = value;

                }
            }
        }
        /// <summary>
        /// Gets the number of GeoObjects in the Block
        /// </summary>
        public int Count
        {
            get
            {
                return containedObjects.Count;
            }
        }
        /// <summary>
        /// Returns the contained object at the given position in the drawing order.
        /// </summary>
        /// <param name="Index">Position of the object, 0 &lt;= Index &lt; <see cref="Count"/></param>
        /// <returns>The object itself (not a copy); it still belongs to the block</returns>
        public IGeoObject Item(int Index)
        {
            return containedObjects[Index];
        }
        private void AddNoNotification(IGeoObject ToAdd)
        {
            if (ToAdd.Owner != null) ToAdd.Owner.Remove(ToAdd);
            lock (this)
            {
                containedObjects.Add(ToAdd);
            }
            ToAdd.WillChangeEvent += new ChangeDelegate(OnWillChange);
            ToAdd.DidChangeEvent += new ChangeDelegate(OnDidChange);
            ToAdd.Owner = this;
            IColorDef cd = ToAdd as IColorDef;
            if (cd != null && cd.ColorDef != null)
                if (cd.ColorDef.Source == ColorDef.ColorSource.fromParent)
                    cd.ColorDef = CDfromParent;
        }
        /// <summary>
        /// Appends an object to the block and makes the block its <see cref="IGeoObject.Owner"/>. If the object currently
        /// belongs to another owner (a <see cref="Model"/> or another block) it is removed from there first. An object whose
        /// color is "from parent" is displayed in the color of this block from now on, and changes of the object are
        /// forwarded as changes of the block. The change raises the change events and is undoable.
        /// </summary>
        /// <param name="ToAdd">The object to add</param>
        public virtual void Add(IGeoObject ToAdd)
        {
            using (new Changing(this, "Remove", ToAdd))
            {
                if (ToAdd.Owner != null) ToAdd.Owner.Remove(ToAdd);
                lock (this)
                {
                    containedObjects.Add(ToAdd);
                }
                ToAdd.WillChangeEvent += new ChangeDelegate(OnWillChange);
                ToAdd.DidChangeEvent += new ChangeDelegate(OnDidChange);
                ToAdd.Owner = this;
                IColorDef cd = ToAdd as IColorDef;
                if (cd != null && cd.ColorDef != null)
                    if (cd.ColorDef.Source == ColorDef.ColorSource.fromParent)
                        cd.ColorDef = CDfromParent;
            }
        }
        /// <summary>
        /// Removes the object at the given position from the block. The object loses its owner and is no longer displayed
        /// with the block; an object whose color is "from parent" no longer follows the color of this block. The change
        /// raises the change events and is undoable.
        /// </summary>
        /// <param name="Index">Position of the object to remove, 0 &lt;= Index &lt; <see cref="Count"/></param>
        public virtual void Remove(int Index)
        {
            using (new Changing(this, "Add", containedObjects[Index]))
            {
                IGeoObject go = containedObjects[Index];
                go.WillChangeEvent -= new ChangeDelegate(OnWillChange);
                go.DidChangeEvent -= new ChangeDelegate(OnDidChange);
                go.Owner = null;
                IColorDef cd = go as IColorDef;
                if (cd != null && cd.ColorDef != null)
                    if (cd.ColorDef.Source == ColorDef.ColorSource.fromParent)
                        cd.ColorDef = ColorDef.CDfromParent;
                lock (this)
                {
                    containedObjects.Remove(Index);
                }
            }
        }
        internal void Remove(IGeoObject go)
        {
            for (int i = 0; i < containedObjects.Count; i++)
            {
                if (containedObjects[i] == go)
                {
                    Remove(i);
                    break;
                }
            }
        }

        /// <summary>
        /// Removes all objects of the given list from the block, see <see cref="Remove(int)"/>. Objects that are not contained
        /// in this block are ignored. The change raises the change events and is undoable as a single step.
        /// </summary>
        /// <param name="ToRemove">The objects to remove</param>
        public virtual void Remove(GeoObjectList ToRemove)
        {
            using (new Changing(this, "Add", new object[] { ToRemove }))
            {
                foreach (IGeoObject go in ToRemove)
                {
                    (this as IGeoObjectOwner).Remove(go);
                }
            }
        }
        /// <summary>
        /// Replaces the contents of the block by the objects of the given list. The objects contained so far lose their
        /// owner, the new objects become owned by this block. The objects are not cloned, so pass copies if the originals
        /// are still in use elsewhere. The change raises the change events and is undoable.
        /// </summary>
        /// <param name="toSet">The new contents of the block</param>
        public virtual void Set(GeoObjectList toSet)
        {
            using (new Changing(this, "Set", new object[] { containedObjects.Clone() }))
            {
                ReplaceContent(toSet);
            }
        }
        /// <summary>
        /// Appends all objects of the given list to the block as a single undoable change, otherwise like
        /// <see cref="Add(IGeoObject)"/> for each object. Unlike the single object overload this method does not remove the
        /// objects from a previous owner, so pass objects that have no owner yet.
        /// </summary>
        /// <param name="ToAdd">The objects to add</param>
        public virtual void Add(GeoObjectList ToAdd)
        {
            using (new Changing(this, "Remove", ToAdd))
            {
                foreach (IGeoObject go in ToAdd)
                {
                    lock (this)
                    {
                        containedObjects.Add(go);
                    }
                    go.WillChangeEvent += new ChangeDelegate(OnWillChange);
                    go.DidChangeEvent += new ChangeDelegate(OnDidChange);
                    go.Owner = this;
                    IColorDef cd = go as IColorDef;
                    if (cd != null && cd.ColorDef != null)
                        if (cd.ColorDef.Source == ColorDef.ColorSource.fromParent)
                            cd.ColorDef = CDfromParent;
                }
            }
        }
        /// <summary>
        /// Inserts an object at the given position in the drawing order of the block. Apart from the position this behaves
        /// like <see cref="Add(IGeoObject)"/>: the object is removed from a previous owner and becomes owned by this block,
        /// the change raises the change events and is undoable.
        /// </summary>
        /// <param name="index">Position at which the object is inserted, 0 &lt;= index &lt;= <see cref="Count"/></param>
        /// <param name="ToAdd">The object to insert</param>
        public virtual void Insert(int index, IGeoObject ToAdd)
        {
            using (new Changing(this, "Remove", ToAdd))
            {
                if (ToAdd.Owner != null) ToAdd.Owner.Remove(ToAdd);
                lock (this)
                {
                    containedObjects.Insert(index, ToAdd);
                }
                ToAdd.WillChangeEvent += new ChangeDelegate(OnWillChange);
                ToAdd.DidChangeEvent += new ChangeDelegate(OnDidChange);
                ToAdd.Owner = this;
                IColorDef cd = ToAdd as IColorDef;
                if (cd != null && cd.ColorDef != null)
                    if (cd.ColorDef.Source == ColorDef.ColorSource.fromParent)
                        cd.ColorDef = CDfromParent;
            }
        }
        private bool isTmpContainer;
        /// <summary>
        /// Marks the block as a temporary container, e.g. the block in which a construction action collects the objects it
        /// is about to create in order to display them. In a temporary container the attributes of the block
        /// (<see cref="Layer"/>, <see cref="ColorDef"/>, <see cref="Style"/>) are copied to the contained objects whenever
        /// they are set, so that the objects carry these attributes when they are taken out of the block later. Setting it
        /// to true copies the attributes immediately. False by default; not saved with the block.
        /// </summary>
        public bool IsTmpContainer
        {
            get
            {
                return isTmpContainer;
            }
            set
            {
                isTmpContainer = value;
                if (isTmpContainer) PropagateAttributes();
            }
        }
        /// <inheritdoc/>
        public override Style Style
        {
            get
            {
                return base.Style;
            }
            set
            {
                base.Style = value;
                if (isTmpContainer) PropagateAttributes();
            }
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
                if (isTmpContainer) PropagateAttributes();
            }
        }
        /// <inheritdoc/>
        public override void PaintTo3DList(IPaintTo3D paintTo3D, ICategorizedDislayLists lists)
        {
            SyncCDfromParent();
            lock (this)
            {
                for (int i = 0; i < containedObjects.Count; ++i)
                {   // die Überprüfung der Sichtbarkeit erfolgt vor dem Aufruf dieser Methode. Deshalb
                    // muss sie auch vor dem Aufruf der enthaltenen Objekte erfolgen. Sonst müsste man bei jedem geoObject
                    // diesen Test machen
                    if (containedObjects[i].IsVisible)
                        containedObjects[i].PaintTo3DList(paintTo3D, lists);
                }
            }
        }
        /// <inheritdoc/>
        public override void PrePaintTo3D(IPaintTo3D paintTo3D)
        {
            // lock (this)
            {
                foreach (IGeoObjectImpl go in containedObjects)
                {
                    go.PrePaintTo3D(paintTo3D);
                }
            }
        }
        /// <summary>
        /// Signature of the handler for <see cref="OnPaintTo3D"/>.
        /// </summary>
        /// <param name="toPaint">The block that is about to be painted</param>
        /// <param name="paintTo3D">The paint interface to paint to</param>
        /// <returns>true if the handler has painted the block itself and the default painting must be skipped, false to let
        /// the block paint its contained objects as usual</returns>
        public delegate bool PaintTo3DDelegate(Block toPaint, IPaintTo3D paintTo3D);
        /// <summary>
        /// Hook to replace the painting of blocks: when set, <see cref="PaintTo3D"/> calls this delegate first and does
        /// nothing more if it returns true. Applies to all blocks. Null by default.
        /// </summary>
        public static PaintTo3DDelegate OnPaintTo3D;
        /// <inheritdoc/>
        public override void PaintTo3D(IPaintTo3D paintTo3D)
        {
            // kommt im Normalfall nicht dran, da der Block beim Darstellen schon aufgelöst wird
            // (wg. der verschiedenen Layer)
            // wird allerdings beim aktiven Objekt aufgerufen
            if (OnPaintTo3D != null && OnPaintTo3D(this, paintTo3D)) return;
            SyncCDfromParent();
            // lock (this) das lock ausgeschaltet, sollte das nicht bei den einzelnen Objekten, vor allem Faces, genügen?
            // 
            {
                foreach (IGeoObjectImpl go in containedObjects)
                {
                    go.PaintTo3D(paintTo3D);
                }
            }
        }
        /// <inheritdoc/>
        public override void PrepareDisplayList(double precision)
        {
            SyncCDfromParent();
            // lock (this)
            {
                foreach (IGeoObjectImpl go in containedObjects)
                {
                    go.PrepareDisplayList(precision);
                }
            }
        }
        /// <inheritdoc/>
        public override BoundingRect GetExtent(Projection projection, ExtentPrecision extentPrecision)
        {
            BoundingRect res = BoundingRect.EmptyBoundingRect;
            // lock (this) kann sich containedObjects währenddessen ändern???
            {
                foreach (IGeoObject go in containedObjects)
                {
                    res.MinMax(go.GetExtent(projection, extentPrecision));
                }
            }
            return res;
        }
        /// <inheritdoc/>
        public override IQuadTreeInsertableZ GetQuadTreeItem(Projection projection, ExtentPrecision extentPrecision)
        {
            QuadTreeCollection res = new QuadTreeCollection(this, projection);
            lock (this)
            {
                for (int i = 0; i < containedObjects.Count; ++i)
                {
                    res.Add(containedObjects[i].GetQuadTreeItem(projection, extentPrecision));
                }
            }
            return res;
        }
        private void PropagateAttributes()
        {
            lock (this)
            {
                for (int i = 0; i < containedObjects.Count; ++i)
                {
                    containedObjects[i].CopyAttributes(this);
                }
            }
        }
        /// <summary>
        /// The name of the block, e.g. the name of the product or assembly when the block stems from a STEP import, or the
        /// name of the block definition when it stems from a DXF file. It is written as the product name on STEP export.
        /// May be null. Setting it raises the change events and is undoable; it is an attribute change, the geometry is not affected.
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
        /// Removes all objects from that block and returns those objects in a new list. The returned objects
        /// have no <see cref="IGeoObject.Owner"/>.
        /// </summary>
        /// <returns>a list with all the objects of this block</returns>
        public GeoObjectList Clear()
        {
            GeoObjectList res = new GeoObjectList(containedObjects);
            using (new Changing(this, "Add", containedObjects.Clone()))
            {
                lock (this)
                {
                    foreach (IGeoObject go in containedObjects)
                    {
                        go.WillChangeEvent -= new ChangeDelegate(OnWillChange);
                        go.DidChangeEvent -= new ChangeDelegate(OnDidChange);
                        go.Owner = null;
                        IColorDef cd = go as IColorDef;
                        if ((cd != null) && (cd.ColorDef != null))
                        {
                            if (cd.ColorDef.Source == ColorDef.ColorSource.fromParent)
                                cd.ColorDef = ColorDef.CDfromParent;
                        }
                    }
                    containedObjects.Clear();
                }
            }
            return res;
        }
        /// <summary>
        /// Replace the list of child objects without fireing a chang event. This is used
        /// by derived classes (e.g. <see cref="Hatch"/> or <see cref="Dimension"/> or user derived classes
        /// to recalculate their contents. The derived classes already have fired the change
        /// event.
        /// </summary>
        /// <param name="NewContent">List of child objects to replace the existing list</param>
        protected void ReplaceContent(GeoObjectList NewContent)
        {
            foreach (IGeoObject go in containedObjects)
            {
                go.WillChangeEvent -= new ChangeDelegate(OnWillChange); // if some software cannot deal with this (Trumpf...) it must be handeled elsewhere
                go.DidChangeEvent -= new ChangeDelegate(OnDidChange);
                go.Owner = null;
                IColorDef cd = go as IColorDef;
                if (cd != null && cd.ColorDef != null)
                    if (cd.ColorDef.Source == ColorDef.ColorSource.fromParent)
                        cd.ColorDef = ColorDef.CDfromParent;
            }
            lock (this)
            {
                containedObjects.Clear();
            }
            foreach (IGeoObject go in NewContent)
            {
                lock (this)
                {
                    containedObjects.Add(go);
                }
                go.WillChangeEvent += new ChangeDelegate(OnWillChange);
                go.DidChangeEvent += new ChangeDelegate(OnDidChange);
                go.Owner = this;
                IColorDef cd = go as IColorDef;
                if (cd != null && cd.ColorDef != null)
                    if (cd.ColorDef.Source == ColorDef.ColorSource.fromParent)
                        cd.ColorDef = CDfromParent;
            }
        }
        /// <inheritdoc/>
        public override IPropertyEntry GetShowProperties(IFrame Frame)
        {
            return new ShowPropertyBlock(this, Frame);
        }
        /// <inheritdoc/>
        public override int NumChildren
        {
            get
            {
                // TODO:  Add Block.NumChildren getter implementation
                return containedObjects.Count;
            }
        }
        internal ColorDef GetCDfromParent() { return CDfromParent; }
        /// <inheritdoc/>
        public override IGeoObject[] OwnedItems
        {
            get
            {
                return containedObjects;
            }
        }
        #region IOctTreeInsertable members
        /// <inheritdoc/>
        public override BoundingCube GetExtent(double precision)
        {
            return GetBoundingCube();
        }
        /// <inheritdoc/>
        public override bool HitTest(ref BoundingCube cube, double precision)
        {
            // lock (this)
            {
                for (int i = 0; i < containedObjects.Count; ++i)
                {
                    if (containedObjects[i].HitTest(ref cube, precision)) return true;
                }
                return false;
            }
        }
        /// <inheritdoc/>
        public override bool HitTest(Projection projection, BoundingRect rect, bool onlyInside)
        {
            // lock (this)
            {
                if (onlyInside)
                {   // alle müssen ganz drin sein
                    for (int i = 0; i < containedObjects.Count; ++i)
                    {
                        if (!containedObjects[i].HitTest(projection, rect, onlyInside)) return false;
                    }
                    return true;
                }
                else
                {   // wenigsten eines muss teilweise drin sein
                    for (int i = 0; i < containedObjects.Count; ++i)
                    {
                        if (containedObjects[i].HitTest(projection, rect, onlyInside)) return true;
                    }
                    return false;
                }
            }
        }
        /// <inheritdoc/>
        public override bool HitTest(Projection.PickArea area, bool onlyInside)
        {
            // lock (this)
            {
                if (onlyInside)
                {   // alle müssen ganz drin sein
                    for (int i = 0; i < containedObjects.Count; ++i)
                    {
                        if (!containedObjects[i].HitTest(area, onlyInside)) return false;
                    }
                    return true;
                }
                else
                {   // wenigsten eines muss teilweise drin sein
                    for (int i = 0; i < containedObjects.Count; ++i)
                    {
                        if (containedObjects[i].HitTest(area, onlyInside)) return true;
                    }
                    return false;
                }
            }
        }
        /// <inheritdoc/>
        public override double Position(GeoPoint fromHere, GeoVector direction, double precision)
        {
            // lock (this)
            {
                double res = double.MaxValue;
                for (int i = 0; i < containedObjects.Count; ++i)
                {
                    double d = containedObjects[i].Position(fromHere, direction, precision);
                    if (d < res) res = d;
                }
                return res;
            }
        }
        #endregion
        #region IColorDef Members
        /// <summary>
        /// The color of the block. Contained objects whose color is "from parent"
        /// (<see cref="CADability.Attribute.ColorDef.ColorSource.fromParent"/>) are displayed in this color and follow it when
        /// it changes; objects with a color of their own are not affected. May be null, the objects "from parent" are then
        /// displayed in the default color. Setting it raises the change events and is undoable.
        /// </summary>
        public virtual ColorDef ColorDef
        {
            get
            {
                return colorDef;
            }
            set
            {
                if (colorDef != value)
                {
                    SetColorDef(ref colorDef, value);
                    if (colorDef != null)
                    {
                        if (CDfromParent != null) CDfromParent.Color = colorDef.Color;
                    }
                    else
                        if (CDfromParent != null) CDfromParent.Color = ColorDef.CDfromParent.Color;
                    UpdateColorSubscription();
                    if (isTmpContainer) PropagateAttributes();
                }
            }
        }
        void IColorDef.SetTopLevel(ColorDef newValue)
        {
            // Like the ColorDef setter, but without change events. The children with CDfromParent
            // show the color of CDfromParent, so it must follow the new color here as well;
            // otherwise a cloned Block (Clone uses CopyAttributes, which ends up here) shows
            // those children in the default color black instead of its own color.
            colorDef = newValue;
            if (CDfromParent != null) CDfromParent.Color = colorDef != null ? colorDef.Color : ColorDef.CDfromParent.Color;
            UpdateColorSubscription();
        }
        void IColorDef.SetTopLevel(ColorDef newValue, bool overwriteChildNullColor)
        {
            (this as IColorDef).SetTopLevel(newValue);
            if (overwriteChildNullColor)
            {
                if (containedObjects != null)
                {
                    for (int i = 0; i < containedObjects.Count; ++i)
                    {
                        if ((containedObjects[i] is IColorDef) && (containedObjects[i] as IColorDef).ColorDef == null) (containedObjects[i] as IColorDef).SetTopLevel(newValue, true);
                    }
                }
            }
        }
        #endregion
        #region ISerializable Members
        /// <summary>
        /// Constructor required by deserialization
        /// </summary>
        /// <param name="info">SerializationInfo</param>
        /// <param name="context">StreamingContext</param>
        protected Block(SerializationInfo info, StreamingContext context)
            : base(info, context)
        {
            CDfromParent = ColorDef.CDfromParent.Clone();
            try
            {
                colorDef = (ColorDef)info.GetValue("ColorDef", typeof(ColorDef));

                refPoint = (GeoPoint)info.GetValue("RefPoint", typeof(GeoPoint));
                containedObjects = (GeoObjectList)info.GetValue("ContainedObjects", typeof(GeoObjectList));
                name = (string)info.GetValue("Name", typeof(string));
                // FinishDeserialization.AddToContext(context,this);
            }
            catch (SerializationException)
            {
                SerializationInfoEnumerator e = info.GetEnumerator();
                while (e.MoveNext())
                {
                    System.Diagnostics.Trace.WriteLine("im Block fehlt: " + e.Name);
                }
            }
        }
        /// <summary>
        /// Writes the data of this object for the legacy binary serialization (<see cref="System.Runtime.Serialization.ISerializable"/>).
        /// Files are written in the JSON format (<see cref="IJsonSerialize"/>) now; the binary format is still read.
        /// </summary>
        /// <param name="info">receives the data</param>
        /// <param name="context">the destination of the serialization</param>
        public override void GetObjectData(SerializationInfo info, StreamingContext context)
        {
            base.GetObjectData(info, context);
            info.AddValue("ColorDef", colorDef);
            info.AddValue("RefPoint", refPoint);
            info.AddValue("ContainedObjects", containedObjects);
            info.AddValue("Name", name);
        }
        #endregion
        #region IDeserializationCallback Members
        //void IDeserializationCallback.OnDeserialization(object sender)
        /// <summary>
        /// Implements <see cref="IDeserializationCallback.OnDeserialization"/> for the legacy binary format: after the whole
        /// object graph has been read, the block registers itself as owner of its contained objects, subscribes to their
        /// change events and reconnects the colors "from parent". Called by the deserialization, not meant to be called by user code.
        /// </summary>
        /// <param name="sender">Not used</param>
        public virtual void OnDeserialization(object sender)
        {
            lock (this)
            {
                (containedObjects as IDeserializationCallback).OnDeserialization(sender); // must be called before this here
                for (int i = 0; i < containedObjects.Count; ++i)
                {
                    containedObjects[i].WillChangeEvent += new ChangeDelegate(OnWillChange);
                    containedObjects[i].DidChangeEvent += new ChangeDelegate(OnDidChange);
                    containedObjects[i].Owner = this;
                }
                ConnectChildrenFromParent();
            }
        }
        #endregion
        /// <summary>
        /// Need to make it public in order to allow inheriting classes to acces this method via base.GetObjectData
        /// </summary>
        /// <param name="data"></param>
        public override void GetObjectData(IJsonWriteData data)
        {
            data.RegisterForSerializationDoneCallback(this);
            base.GetObjectData(data);
            data.AddProperty("ColorDef", colorDef);
            data.AddProperty("RefPoint", refPoint);
            data.AddProperty("ContainedObjects", containedObjects);
            data.AddProperty("Name", name);
        }

        /// <inheritdoc/>
        public override void SetObjectData(IJsonReadData data)
        {
            base.SetObjectData(data);
            refPoint = data.GetProperty<GeoPoint>("RefPoint");
            containedObjects = data.GetProperty<GeoObjectList>("ContainedObjects");
            colorDef = data.GetPropertyOrDefault<ColorDef>("ColorDef");
            name = data.GetPropertyOrDefault<string>("Name");
            data.RegisterForSerializationDoneCallback(this);
        }
        /// <summary>
        /// Implements <see cref="IJsonSerializeDone.SerializationDone"/>. After reading from JSON the contained objects are
        /// completed first, then the block registers itself as their owner, subscribes to their change events and
        /// reconnects the colors "from parent". When writing there is nothing to do. Called by the serialization, not meant
        /// to be called by user code.
        /// </summary>
        /// <param name="jsonSerialize">The serializer; <see cref="JsonSerialize.IsWriting"/> tells the direction</param>
        public virtual void SerializationDone(JsonSerialize jsonSerialize)
        {
            if (jsonSerialize.IsWriting)
            {

            }
            else
            {
                for (int i = 0; i < containedObjects.Count; i++)
                {
                    jsonSerialize.InvokeSerializationDoneCallback(containedObjects[i]);
                }
                lock (this)
                {
                    for (int i = 0; i < containedObjects.Count; ++i)
                    {
                        containedObjects[i].WillChangeEvent += new ChangeDelegate(OnWillChange);
                        containedObjects[i].DidChangeEvent += new ChangeDelegate(OnDidChange);
                        containedObjects[i].Owner = this;
                    }
                    ConnectChildrenFromParent();
                }
            }
        }
        /// <summary>
        /// After reading: the color of the block was set without its setter, so CDfromParent does
        /// not know it yet, and the children with CDfromParent got their own copy of the
        /// CDfromParent that was written. Connect both again, so that these children show the
        /// color of this block and follow its changes, as they did before saving.
        /// </summary>
        private void ConnectChildrenFromParent()
        {
            (this as IColorDef).SetTopLevel(colorDef);
            for (int i = 0; i < containedObjects.Count; ++i)
            {
                if (containedObjects[i] is IColorDef cd && cd.ColorDef != null && cd.ColorDef != CDfromParent
                    && cd.ColorDef.Source == ColorDef.ColorSource.fromParent)
                    cd.SetTopLevel(CDfromParent);
            }
        }
        /// <summary>
        /// The ColorDef whose ColorDidChangeEvent this block is subscribed to, so that the children with
        /// CDfromParent follow when the color of that ColorDef is changed. The ColorDefs of the ColorList live as
        /// long as the project, and the subscription keeps the block alive, so a block only subscribes while it
        /// belongs to a Model (directly or through other blocks). Otherwise every temporary clone, e.g. for the
        /// feedback while dragging, would stay in memory as long as the project.
        /// </summary>
        private ColorDef subscribedColorDef;
        private bool IsInModel()
        {
            IGeoObjectOwner o = Owner;
            while (o is IGeoObject go) o = go.Owner;
            return o is Model;
        }
        private void UpdateColorSubscription()
        {
            ColorDef wanted = IsInModel() ? colorDef : null;
            if (wanted == subscribedColorDef) return;
            if (subscribedColorDef != null) subscribedColorDef.ColorDidChangeEvent -= new AttributeChangeDelegate(colorDef_ColorDidChange);
            subscribedColorDef = wanted;
            if (subscribedColorDef != null)
            {
                subscribedColorDef.ColorDidChangeEvent += new AttributeChangeDelegate(colorDef_ColorDidChange);
                // the color may have changed while the block was not subscribed
                if (CDfromParent != null && CDfromParent.Color != subscribedColorDef.Color) CDfromParent.Color = subscribedColorDef.Color;
            }
        }
        /// <summary>
        /// A block that does not belong to a model is not subscribed to the change event of its color (see
        /// <see cref="subscribedColorDef"/>), so the color of CDfromParent is brought up to date before painting.
        /// </summary>
        private void SyncCDfromParent()
        {
            if (CDfromParent == null) return;
            System.Drawing.Color color = colorDef != null ? colorDef.Color : ColorDef.CDfromParent.Color;
            if (CDfromParent.Color != color) CDfromParent.Color = color;
        }
        private void UpdateColorSubscriptions()
        {
            UpdateColorSubscription();
            if (containedObjects == null) return;
            for (int i = 0; i < containedObjects.Count; ++i)
            {
                if (containedObjects[i] is Block nested) nested.UpdateColorSubscriptions();
            }
        }
        /// <summary>
        /// Overrides <see cref="IGeoObjectImpl.Owner"/>: when the block is added to or removed from a model, it and its
        /// nested blocks subscribe to or unsubscribe from the change event of their color, see <see cref="subscribedColorDef"/>.
        /// </summary>
        public override IGeoObjectOwner Owner
        {
            get
            {
                return base.Owner;
            }
            set
            {
                base.Owner = value;
                UpdateColorSubscriptions();
            }
        }
        private void colorDef_ColorDidChange(object sender, ChangeEventArgs eventArguments)
        {
            if (CDfromParent != null && colorDef != null)
            {
                CDfromParent.Color = colorDef.Color;
            }
        }
        #region IGeoObjectOwner Members

        void CADability.GeoObject.IGeoObjectOwner.Remove(IGeoObject toRemove)
        {
            int ind = containedObjects.IndexOf(toRemove);
            if (ind >= 0) Remove(ind);
        }

        #endregion

        internal void MoveToBack(IGeoObject toMove)
        {
            containedObjects.MoveToBack(toMove);
        }
        internal void MoveToFront(IGeoObject toMove)
        {
            containedObjects.MoveToFront(toMove);
        }

        int IExportStep.Export(ExportStep export, bool topLevel)
        {
            /*
#248 = ADVANCED_BREP_SHAPE_REPRESENTATION( 'Assem1', ( #717, #718, #719, #720, #721, #722, #723, #724, #725, #726, #727 ), #26 );
#727 = AXIS2_PLACEMENT_3D( '', #1437, #1438, #1439 );
#717 = MAPPED_ITEM( '', #1417, #1418 );
#1417 = REPRESENTATION_MAP( #727, #251 );
#1418 = AXIS2_PLACEMENT_3D( '', #2213, #2214, #2215 );
#251 = ADVANCED_BREP_SHAPE_REPRESENTATION( 'A0501_SASIL_plus_00_50_185_3_polig', ( #730 ), #26 );
             */
            List<int> representationItems = new List<int>();
            int mainAxis = export.WriteAxis2Placement3d(GeoPoint.Origin, GeoVector.ZAxis, GeoVector.XAxis);
            for (int i = 0; i < containedObjects.Count; i++)
            {
                if (containedObjects[i] is IExportStep && containedObjects[i].HasValidData())
                {
                    int toMap = (containedObjects[i] as IExportStep).Export(export, true); // true is correct here, because it is part of a map
                    int axis = export.WriteAxis2Placement3d(GeoPoint.Origin, GeoVector.ZAxis, GeoVector.XAxis);
                    int repMap = export.WriteDefinition("REPRESENTATION_MAP(#" + mainAxis.ToString() + ",#" + toMap.ToString() + ")");
                    int mappedItem = export.WriteDefinition("MAPPED_ITEM( '', #" + repMap.ToString() + ",#" + axis.ToString() + ")");
                    representationItems.Add(mappedItem);
                }
            }
            representationItems.Add(mainAxis);
            int sr = export.WriteDefinition("SHAPE_REPRESENTATION(" + ExportStep.StepString(Name) + ",(" + export.ToString(representationItems.ToArray(), true) + "),#4)");
            int product = export.WriteDefinition("PRODUCT( " + ExportStep.StepString(Name) + "," + ExportStep.StepString(Name) + ",'',(#2))");
            int pdf = export.WriteDefinition("PRODUCT_DEFINITION_FORMATION_WITH_SPECIFIED_SOURCE( ' ', 'NONE', #" + product.ToString() + ", .NOT_KNOWN. )");
            int pd = export.WriteDefinition("PRODUCT_DEFINITION( 'NONE', 'NONE', #" + pdf.ToString() + ", #3 )");
            int pds = export.WriteDefinition("PRODUCT_DEFINITION_SHAPE( 'NONE', 'NONE', #" + pd.ToString() + " )");
            export.WriteDefinition("SHAPE_DEFINITION_REPRESENTATION( #" + pds.ToString() + ", #" + sr.ToString() + ")");

            return sr;
        }

    }

    /// <summary>
    /// The <see cref="IQuadTreeInsertableZ"/> item of a composite object (<see cref="Block"/>, <see cref="Dimension"/>,
    /// <see cref="Path"/>, <see cref="Shell"/>, <see cref="Solid"/> ...) in the quadtree of a <see cref="ProjectedModel"/>.
    /// It keeps the quadtree items of the parts in a quadtree of its own, so that the extent, the hit test and the z
    /// position of the composite object are answered by its parts, while <see cref="IQuadTreeInsertable.ReferencedObject"/>
    /// is the composite object itself. Created by <see cref="IGeoObject.GetQuadTreeItem"/> of those objects.
    /// </summary>
    public class QuadTreeCollection : IQuadTreeInsertableZ
    {
        QuadTree allObjects;
        IGeoObject go;
        BoundingRect extent;
        /// <summary>
        /// Creates an empty collection for the given object. The items of the parts are added with <see cref="Add"/>.
        /// </summary>
        /// <param name="go">The composite object this item stands for, returned as <see cref="IQuadTreeInsertable.ReferencedObject"/></param>
        /// <param name="projection">The projection of the quadtree; currently not used by the collection itself</param>
        public QuadTreeCollection(IGeoObject go, Projection projection)
        {
            this.go = go;
            allObjects = new QuadTree();
            extent = BoundingRect.EmptyBoundingRect;
        }
        /// <summary>
        /// Adds the quadtree item of a part and extends the extent of the collection by its extent.
        /// </summary>
        /// <param name="toAdd">The item of a part, usually obtained by <see cref="IGeoObject.GetQuadTreeItem"/></param>
        public void Add(IQuadTreeInsertableZ toAdd)
        {
            allObjects.AddObject(toAdd);
            extent.MinMax(toAdd.GetExtent());
        }
        /// <summary>
        /// Replaces the object this item stands for. <see cref="BlockRef"/> uses it to let the collection that was built for
        /// its flattened block refer to the block reference itself.
        /// </summary>
        /// <param name="go">The object to return as <see cref="IQuadTreeInsertable.ReferencedObject"/></param>
        public void SetOwner(IGeoObject go)
        {
            this.go = go;
        }
        /// <summary>
        /// Returns the items of the parts whose extent overlaps the given rectangle. Nested collections are resolved, so
        /// the result only contains items of simple objects.
        /// </summary>
        /// <param name="rect">The rectangle in the 2d coordinates of the projection</param>
        /// <returns>The matching items, an empty array when there are none</returns>
        public IQuadTreeInsertableZ[] GetObjectsFromRect(ref BoundingRect rect)
        {
            List<IQuadTreeInsertableZ> res = new List<IQuadTreeInsertableZ>();
            ICollection co = allObjects.GetObjectsFromRect(rect);
            foreach (IQuadTreeInsertableZ qi in co)
            {
                if (qi is QuadTreeCollection)
                {
                    res.AddRange((qi as QuadTreeCollection).GetObjectsFromRect(ref rect));
                }
                else
                {
                    res.Add(qi);
                }
            }
            return res.ToArray();
        }
        #region IQuadTreeInsertableZ Members

        double IQuadTreeInsertableZ.GetZPosition(GeoPoint2D p)
        {
            double z = double.MinValue;
            ICollection co = allObjects.GetObjectsFromRect(new BoundingRect(p));
            foreach (IQuadTreeInsertableZ qi in co)
            {
                z = Math.Max(z, qi.GetZPosition(p));
            }
            return z;
        }

        #endregion

        #region IQuadTreeInsertable Members

        BoundingRect IQuadTreeInsertable.GetExtent()
        {
            return extent;
        }

        bool IQuadTreeInsertable.HitTest(ref BoundingRect rect, bool includeControlPoints)
        {   // hier mit QuadTree schneller
            ICollection co = allObjects.GetObjectsFromRect(rect);
            foreach (IQuadTreeInsertableZ qi in co)
            {
                if (qi.HitTest(ref rect, includeControlPoints)) return true;
            }
            return false;
        }

        object IQuadTreeInsertable.ReferencedObject
        {
            get { return go; }
        }

        #endregion
    }
}
