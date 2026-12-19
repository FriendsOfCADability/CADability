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
}
