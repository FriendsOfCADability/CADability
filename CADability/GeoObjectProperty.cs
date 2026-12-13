using System;
using CADability.GeoObject;

namespace CADability.UserInterface
{
    /// <summary>
    /// Display of a Brep object in the property grid. The object is represented by its display name, i.e. "vertex", "face" or "edge" and has no sub properties
    /// </summary>
    internal class BRepObjectProperty : IShowPropertyImpl
    {
        private IFrame frame;
        private object[] brepObjects; // vertex, edge or face
        private object selectedBrepObject;
        private IPropertyEntry[] subEntries;
        private bool highlight;
        public delegate void SelectionChangedDelegate(BRepObjectProperty cp, object selectedBrepObject);
        public event SelectionChangedDelegate SelectionChangedEvent;
        public BRepObjectProperty(string resourceId, IFrame frame)
        {
            this.resourceIdInternal = resourceId;
            this.frame = frame;
            brepObjects = Array.Empty<object>(); // leer initialisieren
        }
        public void SetBRepObjects(object[] geoObjects, object brepObject)
        {
            this.brepObjects = geoObjects;
            this.selectedBrepObject = brepObject;
            subEntries = null; // weg damit, damit es neu gemacht wird
            if (propertyTreeView != null)
            {
                this.Select();
                propertyTreeView.Refresh(this);
                if (geoObjects.Length > 0) propertyTreeView.OpenSubEntries(this, true);
                SimpleNameProperty subEntry = GetObjectNameSubEntry(brepObject);
                if (subEntry != null) propertyTreeView.SelectEntry(subEntry);
            }
        }
        public void SetSelectedBRepObject(object brepObject)
        {	// funktioniert so nicht, selbst Refresh nutzt nichts.
            if (subEntries != null)
            {
                for (int i = 0; i < brepObjects.Length; ++i)
                {
                    BRepObjectProperty cp = subEntries[i] as BRepObjectProperty;
                    // cp.SetSelected(geoObjects[i] == geoObject);
                }
            }
        }
        public bool Highlight
        {
            get
            {
                return highlight;
            }
            set
            {
                highlight = value;
                propertyTreeView?.Refresh(this);
            }
        }
        #region IShowPropertyImpl Overrides
        /// <inheritdoc/>
        public override PropertyEntryType Flags
        {
            get
            {
                PropertyEntryType res = PropertyEntryType.Selectable;
                if (highlight) res |= PropertyEntryType.Highlight;
                res |= PropertyEntryType.GroupTitle;
                if (brepObjects.Length > 0) res |= PropertyEntryType.HasSubEntries;
                return res;
            }
        }
        /// <inheritdoc/>
        public override IPropertyEntry[] SubItems
        {
            get
            {
                if (subEntries == null)
                {
                    subEntries = new IPropertyEntry[brepObjects.Length];
                    for (int i = 0; i < brepObjects.Length; ++i)
                    {
                        string name = "";
                        if (brepObjects[i] is Vertex) name = StringTable.GetString("Vertex.Displayname", StringTable.Category.label);
                        else if (brepObjects[i] is Edge) name = StringTable.GetString("Edge.Displayname", StringTable.Category.label);
                        else if (brepObjects[i] is Face) name = StringTable.GetString("Face.Displayname", StringTable.Category.label);
                        SimpleNameProperty cp = new SimpleNameProperty(name, brepObjects[i], "GeoObject.Object");
                        cp.SelectionChangedEvent += new CADability.UserInterface.SimpleNameProperty.SelectionChangedDelegate(OnBrepObjectSelectionChanged);
                        subEntries[i] = cp;
                    }
                }
                return subEntries;
            }
        }
        #endregion
        private void OnBrepObjectSelectionChanged(SimpleNameProperty cp, object selectedBrepObject)
        {
            if (SelectionChangedEvent != null) SelectionChangedEvent(this, selectedBrepObject);
        }

        private SimpleNameProperty GetObjectNameSubEntry(object selectedGeoObject)
        {
            SimpleNameProperty subEntry = null;

            foreach (IPropertyEntry sp in SubItems)
            {
                if (sp is SimpleNameProperty snp)
                {
                    if (snp.AssociatedObject == selectedGeoObject)
                    {
                        subEntry = snp;
                        break;
                    }
                }
            }

            return subEntry;
        }
    }
    /// <summary>
    /// Darstellung eines GeoObjectInputs im ControlCenter
    /// </summary>
    internal class GeoObjectProperty : IShowPropertyImpl
    {
        private IFrame frame;
        private IGeoObject[] geoObjects;
        private IGeoObject selectedGeoObject;
        private IPropertyEntry[] subEntries;
        private bool highlight;
        public delegate void SelectionChangedDelegate(GeoObjectProperty cp, IGeoObject selectedGeoObject);
        public event SelectionChangedDelegate SelectionChangedEvent;
        public GeoObjectProperty(string resourceId, IFrame frame)
        {
            this.resourceIdInternal = resourceId;
            this.frame = frame;
            geoObjects = Array.Empty<IGeoObject>(); // leer initialisieren
        }
        public void SetGeoObjects(IGeoObject[] geoObjects, IGeoObject selectedGeoObject)
        {
            this.geoObjects = geoObjects;
            this.selectedGeoObject = selectedGeoObject;
            subEntries = null; // weg damit, damit es neu gemacht wird
            if (propertyTreeView != null)
            {
                this.Select();
                propertyTreeView.Refresh(this);
                if (geoObjects.Length > 0) propertyTreeView.OpenSubEntries(this, true);
                SimpleNameProperty subEntry = GetGeoObjectNameSubEntry(selectedGeoObject);
                if (subEntry != null) propertyTreeView.SelectEntry(subEntry);
            }
        }
        public void SetSelectedGeoObject(IGeoObject geoObject)
        {	// funktioniert so nicht, selbst Refresh nutzt nichts.
            if (subEntries != null)
            {
                for (int i = 0; i < geoObjects.Length; ++i)
                {
                    GeoObjectProperty cp = subEntries[i] as GeoObjectProperty;
                    // cp.SetSelected(geoObjects[i] == geoObject);
                }
            }
        }
        public bool Highlight
        {
            get
            {
                return highlight;
            }
            set
            {
                highlight = value;
                if (propertyTreeView != null) propertyTreeView.Refresh(this);
            }
        }
        #region IShowPropertyImpl Overrides
        /// <inheritdoc/>
        public override PropertyEntryType Flags
        {
            get
            {
                PropertyEntryType res = PropertyEntryType.Selectable;
                if (highlight) res |= PropertyEntryType.Highlight;
                res |= PropertyEntryType.GroupTitle;
                if (geoObjects.Length > 0) res |= PropertyEntryType.HasSubEntries;
                return res;
            }
        }
        /// <inheritdoc/>
        public override IPropertyEntry[] SubItems
        {
            get
            {
                if (subEntries == null)
                {
                    subEntries = new IPropertyEntry[geoObjects.Length];
                    for (int i = 0; i < geoObjects.Length; ++i)
                    {
                        SimpleNameProperty cp = new SimpleNameProperty(geoObjects[i].Description, geoObjects[i], "GeoObject.Object");
                        cp.SelectionChangedEvent += new CADability.UserInterface.SimpleNameProperty.SelectionChangedDelegate(OnGeoObjectSelectionChanged);
                        subEntries[i] = cp;
                    }
                }
                return subEntries;
            }
        }
        #endregion
        private void OnGeoObjectSelectionChanged(SimpleNameProperty cp, object selectedGeoObject)
        {
            if (SelectionChangedEvent != null) SelectionChangedEvent(this, selectedGeoObject as IGeoObject);
        }
        private SimpleNameProperty GetGeoObjectNameSubEntry(IGeoObject selectedGeoObject)
        {
            SimpleNameProperty subEntry = null;

            foreach (IPropertyEntry sp in SubItems)
            {
                if (sp is SimpleNameProperty snp)
                {
                    if (snp.AssociatedObject == selectedGeoObject)
                    {
                        subEntry = snp;
                        break;
                    }
                }
            }

            return subEntry;
        }
    }

    /// <summary>
    /// Displays a simple string as a selectable entry in the property grid. An arbitrary object can be associated with the
    /// entry; it is reported by the <see cref="SelectionChangedEvent"/> when the entry is selected. Optionally the entry has
    /// a context menu, whose commands are forwarded to the <see cref="OnCommandEvent"/>. Apart from that it has no function.
    /// </summary>
    internal sealed class SimpleNameProperty : IShowPropertyImpl, ICommandHandler
    {
        private readonly string name;

        private readonly string contextMenuResourceId;
        public SimpleNameProperty(string name, object associatedObject, string resourceId)
        {
            this.name = name;
            this.AssociatedObject = associatedObject;
            base.resourceIdInternal = resourceId;
        }
        public SimpleNameProperty(string name, object associatedObject, string resourceId, string contextMenuResourceId)
        {
            this.name = name;
            this.AssociatedObject = associatedObject;
            base.resourceIdInternal = resourceId;
            this.contextMenuResourceId = contextMenuResourceId;
        }
        public object AssociatedObject { get; }

        public delegate void SelectionChangedDelegate(SimpleNameProperty cp, object associatedObject);
        public event SelectionChangedDelegate SelectionChangedEvent;
        #region IShowPropertyImpl Overrides
        public override MenuWithHandler[] ContextMenu => MenuResource.LoadMenuDefinition(contextMenuResourceId, false, this);

        /// <inheritdoc/>
        public override PropertyEntryType Flags
        {
            get
            {
                PropertyEntryType res;
                if (IsSelected) res = PropertyEntryType.Selectable | PropertyEntryType.Selected;
                else res = PropertyEntryType.Selectable;
                if (contextMenuResourceId != null)
                {
                    res |= PropertyEntryType.ContextMenu;
                }
                res |= PropertyEntryType.GroupTitle;
                return res;
            }
        }

        public override string LabelText
        {
            get => name;
            set => base.LabelText = value;
        }
        /// <summary>
        /// Whether this entry is the selected entry of the property page it is shown in. Setting it selects the entry,
        /// or unselects it when it is the selected entry; while the entry is not shown, setting it has no effect.
        /// </summary>
        private bool IsSelected
        {
            get
            {
                return propertyPage != null && propertyPage.GetCurrentSelection() == this;
            }
            set
            {
                if (propertyPage == null) return;
                if (value) propertyPage.SelectEntry(this);
                else if (propertyPage.GetCurrentSelection() == this) propertyPage.SelectEntry(null);
            }
        }
        /// <inheritdoc/>
        public override void Selected(IPropertyEntry previousSelected)
        {
            SelectionChangedEvent?.Invoke(this, AssociatedObject);
        }
        #endregion

        #region ICommandHandler Members
        public delegate bool OnCommandDelegate(SimpleNameProperty sender, string menuId);
        public delegate bool OnUpdateCommandDelegate(SimpleNameProperty sender, string menuId, CommandState commandState);
        public event OnCommandDelegate OnCommandEvent;
        public event OnUpdateCommandDelegate OnUpdateCommandEvent;
        bool ICommandHandler.OnCommand(string menuId)
        {
            if (OnCommandEvent != null) 
                return OnCommandEvent(this, menuId);
            return false;
        }

        bool ICommandHandler.OnUpdateCommand(string menuId, CommandState commandState)
        {
            if (OnUpdateCommandEvent != null) 
                return OnUpdateCommandEvent(this, menuId, commandState);
            return false;
        }
        void ICommandHandler.OnSelected(MenuWithHandler selectedMenuItem, bool selected) { }

        #endregion
    }
}
