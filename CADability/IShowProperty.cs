using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;

namespace CADability.UserInterface
{
    /// <summary>
    /// Called with <paramref name="startModifying"/> true when the user presses the mouse button to modify a value (e.g. a
    /// point) with the mouse; <paramref name="sender"/> identifies the property, so that the value can be changed without
    /// knowing the object. Called with <paramref name="startModifying"/> false when the user types into the edit field
    /// instead: the mouse action for this value must then be cancelled.
    /// </summary>
    /// <param name="sender">the property entry whose value is modified</param>
    /// <param name="startModifying">true: the modification with the mouse starts, false: it is cancelled</param>
    public delegate void ModifyWithMouseDelegate(IPropertyEntry sender, bool startModifying);

    /// <summary>
    /// Handler for <see cref="IPropertyEntry.PropertyEntryChangedStateEvent"/>: the entry <paramref name="sender"/> was
    /// added to or removed from a property page, selected or unselected, opened or closed, or an edit of its value
    /// ended. <paramref name="args"/> tells which of these happened (<see cref="StateChangedArgs.EventState"/>).
    /// </summary>
    /// <param name="sender">the entry whose state changed</param>
    /// <param name="args">the kind of change</param>
    public delegate void PropertyEntryChangedStateDelegate(IPropertyEntry sender, StateChangedArgs args);

    /// <summary>
    /// The argument of <see cref="IPropertyEntry.PropertyEntryChangedStateEvent"/>: tells which change of state an entry
    /// of the property page reports (<see cref="EventState"/>). The entry creates the object when it raises the event, a
    /// handler only reads it.
    /// </summary>
    public class StateChangedArgs : EventArgs
    {
        /// <summary>
        /// The kinds of state change an entry reports.
        /// </summary>
        public enum State
        {
            /// <summary>The entry was opened, its sub entries are now shown.</summary>
            OpenSubEntries,
            /// <summary>The entry was closed, its sub entries are now hidden.</summary>
            CollapseSubEntries,
            /// <summary>The entry became the selected entry of its property page.</summary>
            Selected,
            /// <summary>The entry is no longer the selected entry of its property page.</summary>
            UnSelected,
            /// <summary>The entry was added to a property page.</summary>
            Added,
            /// <summary>The entry was removed from its property page.</summary>
            Removed,
            /// <summary>Editing the value of the entry in the text box ended and the value has been set (reported by <see cref="EditableProperty{T}"/>).</summary>
            EditEnded
        }
        private State state;
        /// <summary>
        /// Creates the argument for the given kind of change.
        /// </summary>
        /// <param name="state">the change that is reported</param>
        public StateChangedArgs(State state)
        {
            this.state = state;
        }
        /// <summary>
        /// The change that the event reports.
        /// </summary>
        public State EventState
        {
            get { return state; }
        }
    }

    /// <summary>
    /// Implemented by the property entries of values that have a hotspot in the drawing and can be modified with the mouse
    /// (points, lengths, radii, angles), so that an action can select them and start the modification.
    /// </summary>
    public interface IConstructProperty
    {
        /// <summary>
        /// Selects the entry in its property page so that the value can be typed, e.g. after the user picked the
        /// hotspot of the value in the drawing.
        /// </summary>
        void SetFocus();
        /// <summary>
        /// Returns the position of the hotspot which represents the value in the drawing. For a point property this is
        /// the point itself, for a length, radius or angle it is the position the owner set with <see cref="SetHotspotPosition"/>.
        /// </summary>
        /// <returns>the hotspot position in world coordinates</returns>
        GeoPoint GetHotspotPosition();
        /// <summary>
        /// Starts modifying the value with the mouse, as if the user had dragged its hotspot: the entry raises its
        /// ModifyWithMouse event (see <see cref="ModifyWithMouseDelegate"/>) and the owning action or object follows the
        /// mouse until the user clicks or types a value.
        /// </summary>
        void StartModifyWithMouse();
        /// <summary>
        /// Sets the position of the hotspot in the drawing which represents this value. Used by the owner of values that
        /// have no position of their own, like a length, a radius or an angle (e.g. the end of the major axis for the
        /// major radius of an ellipse).
        /// </summary>
        /// <param name="Here">the hotspot position in world coordinates</param>
        void SetHotspotPosition(GeoPoint Here);
    }

    /// <summary>
    /// Base class of many property entries of CADability: the project, models, views, settings, lists of attributes and
    /// others. It implements <see cref="IPropertyEntry"/> with virtual members, which derived classes override; most of
    /// them override <see cref="Flags"/> and <see cref="SubItems"/>. The name comes from version 1.x, where the class
    /// also implemented the interface IShowProperty, which version 2.0 removed. New entries usually derive from
    /// <see cref="PropertyEntryImpl"/>.
    /// </summary>
    public class IShowPropertyImpl : IPropertyEntry
    {
        /// <summary>
        /// The property page this entry is currently shown in, or null. The older name of <see cref="propertyPage"/>,
        /// kept for the derived classes that still use it.
        /// </summary>
        protected IPropertyPage propertyTreeView => propertyPage;
        /// <summary>
        /// Overrides the label text, which is normally retrieved from the <see cref="StringTable"/>
        /// with the <see cref="resourceIdInternal"/>
        /// </summary>
        protected string labelTextInternal;

        /// <summary>
        /// The resourceId specifies both the label text and the tooltip text. The label text
        /// is loaded from the <see cref="StringTable"/> with the ID resourceId+".Label" the 
        /// tooltip text is loaded with the id resourceId+".ShortInfo" or resourceId+".DetailedInfo".
        /// You may extend the StringTable and ues your own resourceId values according to this scheme. (see
        /// <see cref="StringTable.AddStrings(System.Xml.XmlDocument)"/>)
        /// </summary>
        protected string resourceIdInternal;
        private bool readOnly; // default: false!
        private bool editingLabel; // set by StartEdit: the label, not the value, is being edited
        private IFrame frame; // fallback while the entry is not shown in a property page
        /// <summary>
        /// The frame of the property page this entry is shown in; while it is not shown, the frame passed to the
        /// constructor, or the main frame (<see cref="FrameImpl.MainFrame"/>).
        /// </summary>
        public virtual IFrame Frame
        {
            get
            {
                if (propertyPage != null) frame = propertyPage.Frame;
                if (frame == null) frame = FrameImpl.MainFrame;
                return frame;
            }
            set
            {
                frame = value;
            }
        }
        /// <summary>
        /// Creates the entry with the frame it belongs to, which <see cref="Frame"/> returns as long as the entry is not
        /// shown in a property page.
        /// </summary>
        /// <param name="frame">the frame, may be null</param>
        protected IShowPropertyImpl(IFrame frame)
        {
            this.frame = frame;
        }
        /// <summary>
        /// Creates the entry without a frame; <see cref="Frame"/> then returns the frame of the property page the entry
        /// is shown in, or the main frame (<see cref="FrameImpl.MainFrame"/>).
        /// </summary>
        protected IShowPropertyImpl()
        {
            this.frame = null;
        }
        /// <summary>
        /// Implementation of <see cref="IPropertyEntry.Opened"/>: raises <see cref="PropertyEntryChangedStateEvent"/>
        /// and, when the entry is read only, makes the sub entries read only as well.
        /// </summary>
        /// <param name="IsOpen">true: now open, false: now closed</param>
        public virtual void Opened(bool IsOpen)
        {
            if (IsOpen)
            {
                PropertyEntryChangedState(new StateChangedArgs(StateChangedArgs.State.OpenSubEntries));
            }
            else
            {
                PropertyEntryChangedState(new StateChangedArgs(StateChangedArgs.State.CollapseSubEntries));
            }
            if (IsOpen && readOnly)
            {
                // read only is inherited by all sub entries, but not reset: an entry that is not read only
                // (e.g. that of a face) may have read only sub entries
                IPropertyEntry[] subItems = SubItems;
                if (subItems != null)
                {
                    foreach (IPropertyEntry sub in subItems) sub.ReadOnly = true;
                }
            }
        }
        /// <summary>
        /// Opens or closes this entry if it is currently shown in a property page
        /// </summary>
        /// <param name="open">true: open, false: close</param>
        public virtual void ShowOpen(bool open)
        {
            propertyPage?.OpenSubEntries(this, open);
        }
        /// <summary>
        /// Implementation of <see cref="IPropertyEntry.Select"/>: selects this entry if it is currently shown in a
        /// property page
        /// </summary>
        public virtual void Select()
        {
            propertyPage?.SelectEntry(this);
        }
        /// <summary>
        /// The label text: <see cref="labelTextInternal"/> if it is set, otherwise the string resourceId+".Label" of the
        /// <see cref="StringTable"/>. Setting it sets <see cref="labelTextInternal"/>.
        /// </summary>
        public virtual string LabelText
        {
            get
            {
                if (labelTextInternal != null) return labelTextInternal;
                return StringTable.GetString(resourceIdInternal + ".Label");
            }
            set
            {
                labelTextInternal = value;
            }
        }
        /// <summary>
        /// Called when the user has edited the label (see <see cref="PropertyEntryType.LabelEditable"/>) and the edit
        /// ended with a changed text. Override it to rename the object the entry stands for. Does nothing by default.
        /// </summary>
        /// <param name="NewText">the new text</param>
        public virtual void LabelChanged(string NewText) { }
        /// <inheritdoc/>
        public virtual bool ReadOnly
        {
            get { return readOnly; }
            set
            {
                readOnly = value;
                // only remember it, the sub entries may not exist yet (see Opened)
            }
        }
        /// <summary>
        /// Called when the contents of the entry may have changed. Does nothing by default; an entry that shows a value
        /// overrides it to redisplay the value.
        /// </summary>
        public virtual void Refresh()
        {
        }
        internal bool IsOpen
        {
            get
            {
                if (propertyTreeView != null)
                    return (this as IPropertyEntry).IsOpen;
                return false;
            }
        }
        private bool isOpen = false;
        bool IPropertyEntry.IsOpen
        {
            get
            {
                return isOpen;
            }
            set
            {
                isOpen = value;
                Opened(isOpen);
            }
        }

        /// <summary>
        /// Whether the entry offers a drop down list of choices for its value, which adds <see cref="PropertyEntryType.DropDown"/>
        /// to the default <see cref="Flags"/>. The default is false: drop down lists are provided by
        /// <see cref="MultipleChoiceProperty"/>, which derives from <see cref="PropertyEntryImpl"/>.
        /// </summary>
        protected virtual bool HasDropDownButton => false;
        /// <summary>
        /// Whether the value of the entry may be edited in the text box of the property page: by default true unless
        /// <see cref="ReadOnly"/> is set. Together with a non-null <see cref="Value"/> it yields
        /// <see cref="PropertyEntryType.ValueEditable"/> in the default <see cref="Flags"/>.
        /// </summary>
        protected virtual bool ValueIsEditable => !ReadOnly;
        /// <summary>
        /// Implementation of <see cref="IPropertyEntry.Flags"/>. The default is <see cref="PropertyEntryType.Selectable"/>,
        /// with <see cref="PropertyEntryType.DropDown"/> when <see cref="HasDropDownButton"/> is true,
        /// <see cref="PropertyEntryType.ValueEditable"/> when <see cref="ValueIsEditable"/> is true and there is a
        /// <see cref="Value"/>, and <see cref="PropertyEntryType.HasSubEntries"/> when there are <see cref="SubItems"/>.
        /// Most derived classes override it.
        /// </summary>
        public virtual PropertyEntryType Flags
        {
            get
            {
                PropertyEntryType res = PropertyEntryType.Selectable;
                if (HasDropDownButton) res |= PropertyEntryType.DropDown;
                if (ValueIsEditable && Value != null) res |= PropertyEntryType.ValueEditable;
                IPropertyEntry[] subItems = SubItems;
                if (subItems != null && subItems.Length > 0) res |= PropertyEntryType.HasSubEntries;
                return res;
            }
        }
        /// <summary>
        /// Implementation of <see cref="IPropertyEntry.Label"/>: gets or sets <see cref="LabelText"/>.
        /// </summary>
        public virtual string Label
        {
            get
            {
                return LabelText;
            }
            set
            {
                LabelText = value;
            }
        }
        /// <summary>
        /// Implementation of <see cref="IPropertyEntry.Value"/>: the text shown in the value column. The default is null,
        /// which means the entry has no value column; entries that show a value override it.
        /// </summary>
        public virtual string Value => null;
        /// <summary>
        /// Implementation of <see cref="IPropertyEntry.ResourceId"/>: the resource id of the entry (<see cref="resourceIdInternal"/>),
        /// which the property page uses for the tool tip and which <see cref="FindSubItem"/> and
        /// <see cref="IPropertyPage.FindFromHelpLink"/> use to identify the entry.
        /// </summary>
        public virtual string ResourceId => resourceIdInternal;
        /// <inheritdoc/>
        public object Parent { get; set; }
        /// <summary>
        /// Implementation of <see cref="IPropertyEntry.SubItems"/>: the entries shown below this entry when it is opened.
        /// The default has none and returns an empty array.
        /// </summary>
        public virtual IPropertyEntry[] SubItems => new IPropertyEntry[0];
        /// <summary>
        /// Implementation of <see cref="IPropertyEntry.ButtonClicked"/>. The base implementation throws a
        /// <see cref="NotImplementedException"/>; an entry whose <see cref="Flags"/> announce a button (OK, cancel, check
        /// box, lock symbol, direct menu, value as button) must override it.
        /// </summary>
        /// <param name="button">the button that was clicked</param>
        public virtual void ButtonClicked(PropertyEntryButton button)
        {
            throw new NotImplementedException();
        }
        /// <summary>
        /// Implementation of <see cref="IPropertyEntry.OpenOrCloseSubEntries"/>: toggles <see cref="IPropertyEntry.IsOpen"/>,
        /// which notifies the entry via <see cref="Opened"/>.
        /// </summary>
        /// <returns>the number of sub items that became visible, or the negative number of sub items that were hidden</returns>
        public int OpenOrCloseSubEntries()
        {
            if ((this as IPropertyEntry).IsOpen)
            {
                int n = SubItems.Length;
                (this as IPropertyEntry).IsOpen = false;
                return -n;
            }
            else
            {
                (this as IPropertyEntry).IsOpen = true;
                return SubItems.Length;
            }
        }
        /// <summary>
        /// The property page this entry is currently shown in, set by <see cref="Added(IPropertyPage)"/> and cleared by
        /// <see cref="Removed(IPropertyPage)"/>. Null while the entry is not shown.
        /// </summary>
        protected IPropertyPage propertyPage;
        /// <summary>
        /// Implementation of <see cref="IPropertyEntry.Added"/>: memorizes the property page in <see cref="propertyPage"/>.
        /// It does not raise the state changed event. Override it to
        /// subscribe to events while the entry is displayed, and call the base implementation.
        /// </summary>
        /// <param name="pp">the property page the entry was added to</param>
        public virtual void Added(IPropertyPage pp)
        {
            propertyPage = pp;
            // Parent = pp;  no! all items and subitems will have the Added called, but changing theis parent would be wrong
        }
        /// <summary>
        /// Implementation of <see cref="IPropertyEntry.Removed"/>: forgets the property page. Override it to unsubscribe
        /// from events, and call the base implementation.
        /// </summary>
        /// <param name="pp">the property page the entry was removed from</param>
        public virtual void Removed(IPropertyPage pp)
        {
            propertyPage = null;
        }
        /// <summary>
        /// Implementation of <see cref="IPropertyEntry.ContextMenu"/>: the default returns null. An entry whose
        /// <see cref="Flags"/> contain <see cref="PropertyEntryType.ContextMenu"/> must override it.
        /// </summary>
        public virtual MenuWithHandler[] ContextMenu
        {
            get
            {
                return null;
            }
        }
        /// <summary>
        /// Implementation of <see cref="IPropertyEntry.GetDropDownList"/>. Entries derived from this class have no drop
        /// down list (see <see cref="HasDropDownButton"/>), the method throws a <see cref="NotImplementedException"/>.
        /// </summary>
        /// <returns>the list of choices; this implementation never returns</returns>
        public string[] GetDropDownList()
        {   // must be implemented in those properties which set HasDropDownButton to true
            throw new NotImplementedException();
        }
        /// <summary>
        /// Implementation of <see cref="IPropertyEntry.StartEdit"/>: remembers whether the label or the value is edited.
        /// Override it when the entry has to prepare for an edit, e.g. remember the value before the edit, and call the
        /// base implementation if <see cref="LabelChanged"/> is to be called for an edited label.
        /// </summary>
        /// <param name="editValue">true: the value is edited, false: the label is edited</param>
        public virtual void StartEdit(bool editValue)
        {
            editingLabel = !editValue;
        }
        /// <summary>
        /// Implementation of <see cref="IPropertyEntry.EndEdit"/>: after an edit of the label that was not aborted and
        /// changed the text, it calls <see cref="LabelChanged"/>. An entry with an editable value overrides it to take
        /// over (or, when aborted, discard) the text that was entered.
        /// </summary>
        /// <param name="aborted">true: the edit was aborted (Escape), false: it ended normally</param>
        /// <param name="modified">true: the text was changed while editing</param>
        /// <param name="newValue">the text as it was when editing ended</param>
        public virtual void EndEdit(bool aborted, bool modified, string newValue)
        {
            if (editingLabel && !aborted && modified) LabelChanged(newValue);
            editingLabel = false;
        }
        /// <summary>
        /// Implementation of <see cref="IPropertyEntry.EditTextChanged"/>: accepts every text and returns true. Override
        /// it to check the text while it is typed and to apply it immediately.
        /// </summary>
        /// <param name="newValue">the current text of the text box</param>
        /// <returns>true when the text is acceptable, false to show the error symbol with the text of <see cref="GetErrorText"/></returns>
        public virtual bool EditTextChanged(string newValue) { return true; }
        /// <summary>
        /// Implementation of <see cref="IPropertyEntry.GetErrorText"/>: returns an empty string. Override it together with
        /// <see cref="EditTextChanged"/> to explain why a text was rejected.
        /// </summary>
        /// <returns>the error text, empty by default</returns>
        public virtual string GetErrorText(){ return ""; }
        int IPropertyEntry.Index { get; set; }
        int IPropertyEntry.IndentLevel { get; set; }
        /// <summary>
        /// Implementation of <see cref="IPropertyEntry.Selected"/>: raises <see cref="PropertyEntryChangedStateEvent"/>
        /// with <see cref="StateChangedArgs.State.Selected"/>.
        /// </summary>
        /// <param name="previousSelected">the entry that was selected before, may be null</param>
        public virtual void Selected(IPropertyEntry previousSelected)
        {
            PropertyEntryChangedState(new StateChangedArgs(StateChangedArgs.State.Selected));
        }
        /// <summary>
        /// Implementation of <see cref="IPropertyEntry.UnSelected"/>: raises <see cref="PropertyEntryChangedStateEvent"/>
        /// with <see cref="StateChangedArgs.State.UnSelected"/>.
        /// </summary>
        /// <param name="nowSelected">the entry that is selected instead, may be null</param>
        public virtual void UnSelected(IPropertyEntry nowSelected)
        {
            PropertyEntryChangedState(new StateChangedArgs(StateChangedArgs.State.UnSelected));
        }
        /// <summary>
        /// Implementation of <see cref="IPropertyEntry.ListBoxSelected"/>: does nothing, since entries derived from this
        /// class have no drop down list.
        /// </summary>
        /// <param name="selectedIndex">the index of the chosen item in the list of <see cref="GetDropDownList"/></param>
        public virtual void ListBoxSelected(int selectedIndex) { }
        /// <inheritdoc/>
        public bool DeferUpdate { get; set; } = false;
        bool IPropertyEntry.IsLocked { get => false; set => throw new NotImplementedException(); }

        /// <inheritdoc/>
        public event PropertyEntryChangedStateDelegate PropertyEntryChangedStateEvent;
        /// <summary>
        /// Raises <see cref="PropertyEntryChangedStateEvent"/> with the given arguments. The standard implementations of
        /// <see cref="Selected(IPropertyEntry)"/>, <see cref="UnSelected(IPropertyEntry)"/> and <see cref="Opened"/> use
        /// it; a derived class may report further changes.
        /// </summary>
        /// <param name="args">the change to report</param>
        protected void PropertyEntryChangedState(StateChangedArgs args)
        {
            PropertyEntryChangedStateEvent?.Invoke(this, args);
        }

        /// <summary>
        /// Implementation of <see cref="IPropertyEntry.FindSubItem"/>: returns this entry when its <see cref="ResourceId"/>
        /// (or, when it has none, its label text) equals <paramref name="helpResourceID"/>, otherwise searches the
        /// <see cref="SubItems"/> recursively, whether they are open or not.
        /// </summary>
        /// <param name="helpResourceID">the resource id (or label text) to look for</param>
        /// <returns>the entry found, or null</returns>
        public virtual IPropertyEntry FindSubItem(string helpResourceID)
        {   // also check for LabeText, which would be the name of an item in the list
            if (ResourceId == helpResourceID || (string.IsNullOrEmpty(ResourceId) && labelTextInternal == helpResourceID)) return this;
            IPropertyEntry[] subItems = SubItems;
            if (subItems == null) return null;
            for (int i = 0; i < subItems.Length; i++)
            {
                IPropertyEntry found = subItems[i].FindSubItem(helpResourceID);
                if (found != null) return found;
            }
            return null;
        }
    }

    /// <summary>
    /// Simple group-entry into the treeview of the control center. The resourceId
    /// specifies the text that is displayed. Use AddSubEntry to add al the subentries
    /// for this group entry. All subentries must be added before this group entry is displayed.
    /// </summary>

    public class ShowPropertyGroup : PropertyEntryImpl
    {
        /// <summary>
        /// Creates an empty group whose label is the string <paramref name="resourceId"/> of the <see cref="StringTable"/>.
        /// Add the sub entries with <see cref="AddSubEntry"/> or <see cref="AddSubEntries"/> before the group is displayed.
        /// </summary>
        /// <param name="resourceId">the resource id of the label text</param>
        public ShowPropertyGroup(string resourceId)
        {
            base.resourceIdInternal = resourceId;
            subEntriesInternal = new IPropertyEntry[0];
        }
        /// <summary>
        /// The sub entries of the group, which <see cref="SubItems"/> returns. Never null.
        /// </summary>
        protected IPropertyEntry[] subEntriesInternal;
        /// <summary>
        /// Removes all sub entries from the group. The property page is not notified; when the group is already
        /// displayed, call <see cref="PropertyEntryImpl.Refresh()"/> afterwards.
        /// </summary>
        public void ClearSubEntries()
        {
            subEntriesInternal = new IPropertyEntry[0];
        }
        /// <summary>
        /// Appends an entry to the sub entries of the group.
        /// </summary>
        /// <param name="ToAdd">the entry to add</param>
        public void AddSubEntry(IPropertyEntry ToAdd)
        {
            ArrayList al = new ArrayList(subEntriesInternal);
            al.Add(ToAdd);
            subEntriesInternal = (IPropertyEntry[])al.ToArray(typeof(IPropertyEntry));
        }
        /// <summary>
        /// Appends several entries to the sub entries of the group, in the given order.
        /// </summary>
        /// <param name="ToAdd">the entries to add</param>
        public void AddSubEntries(params IPropertyEntry[] ToAdd)
        {
            ArrayList al = new ArrayList(subEntriesInternal);
            al.AddRange(ToAdd);
            subEntriesInternal = (IPropertyEntry[])al.ToArray(typeof(IPropertyEntry));
        }
        /// <inheritdoc/>
        public override PropertyEntryType Flags => PropertyEntryType.GroupTitle | PropertyEntryType.HasSubEntries;
        /// <inheritdoc/>
        public override IPropertyEntry[] SubItems
        {
            get
            {
                return subEntriesInternal;
            }
        }

    }

    /// <summary>
    /// Implemented by controls that want more control over what the info popup (tooltip) shows, e.g. texts that
    /// change dynamically or different texts depending on the position of the cursor.
    /// </summary>
    public interface IInfoProvider
    {
        /// <summary>
        /// Returns an index that tells which of several texts is to be shown at the cursor position.
        /// </summary>
        /// <param name="ScreenCursorPosition">the position of the cursor in screen coordinates</param>
        /// <returns>the index of the text, 0 when there is only one text, or -1 when nothing is to be shown at this position</returns>
        int GetPositionIndex(Point ScreenCursorPosition);
        /// <summary>
        /// Returns the text to show in the info popup for the given position index and level of detail.
        /// </summary>
        /// <param name="Index">the position index from <see cref="GetPositionIndex"/></param>
        /// <param name="Level">the level of detail (short or detailed)</param>
        /// <returns>the text to show</returns>
        string GetInfoText(int Index, InfoLevelMode Level);
        /// <summary>
        /// Retursn a preferred position for the InfoPopup (tooltip) relative to the cursor
        /// position. If 0 is returned, the InfoPopup will find a default position. A positive
        /// value is the number of pixels below the cursor position, a negative value above the
        /// cursor position.
        /// </summary>
        /// <param name="Index"></param>
        /// <returns></returns>
        int GetVerticalPosition(int Index);
    }

    /* IWindowlessControl:
     * Der jeweilige Container enthält statt Controls WindowlessControls.
     * Er kennt gleichzeitig die Rechtecke, auf der sich die Controls aufhalten.
     * Man könnte mit einem QuadTree die WindowlessControls halten, um schnell über die Koordinate
     * zum Control zu kommen, muss aber nicht.
     * Mouse und Paint Messages werden weitergeleitet an das oder die betreffenden WindowlessControls.
     * Beim MouseMove sucht der Container das betreffende Control und gibt dorthin den MouseMove mit 
     * korrigierter Koordinate. Beim Paint können es mehrere Koordinaten sein.
     * Ein WindowlessControl kennt auch das Control in dem es sich aufhält. Es kann bei Bedarf 
     * ein EditControl erzeugen und dem ParentControl zufügen und auch wieder entfernen.
     */

    // Interface for Objects in the ControlCenter. 
    // The ControlCenter is unlimited in the number of controls it may contain in contrast to a Windows.Forms.Control which is limited.
    // Objects implementing this interface act like Controls getting only those notifications provided in this interface.
    // this interface enables the implementing object to react on mouse and paint messages like a Control does.
    // PRELIMINARY! may be extended in future!

}
