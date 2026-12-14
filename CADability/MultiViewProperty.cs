

namespace CADability.UserInterface
{
    /// <summary>
    /// Property entry that groups the property entries of several views (<see cref="IView"/>) of a project under one
    /// title in the property grid and provides the context menu for managing the views ("MenuId.ViewProperty").
    /// </summary>

    public class MultiViewProperty : PropertyEntryImpl
    {
        private IView[] views;
        private IFrame frame;
        private IPropertyEntry[] subEntries;
        /// <summary>
        /// Creates the entry for the given views; their property entries (<see cref="IView.GetPropertyEntry(IFrame)"/>)
        /// become the sub entries.
        /// </summary>
        /// <param name="views">The views to show</param>
        /// <param name="frame">The frame the views belong to; its project handles the context menu</param>
        public MultiViewProperty(IView[] views, IFrame frame)
        {
            this.views = views;
            this.frame = frame;
            base.resourceIdInternal = "MultiViewProperty";
        }
        #region IPropertyEntry Members
        /// <inheritdoc/>
        public override PropertyEntryType Flags
        {
            get
            {
                PropertyEntryType flags = PropertyEntryType.Selectable | PropertyEntryType.ContextMenu;
                flags |= PropertyEntryType.GroupTitle;
                if (views.Length > 0) flags |= PropertyEntryType.HasSubEntries;
                return flags;
            }
        }
        /// <inheritdoc/>
        public override MenuWithHandler[] ContextMenu
        {
            get
            {
                return MenuResource.LoadMenuDefinition("MenuId.ViewProperty", false, frame.Project);
            }
        }
        /// <inheritdoc/>
        public override IPropertyEntry[] SubItems
        {
            get
            {
                if (subEntries == null)
                {
                    subEntries = new IPropertyEntry[views.Length];
                    for (int i = 0; i < views.Length; ++i)
                    {
                        subEntries[i] = views[i].GetPropertyEntry(frame);
                    }
                }
                return subEntries;
            }
        }
        /// <inheritdoc/>
        public override void Removed(IPropertyPage propertyPage)
        {
            base.Removed(propertyPage);
            subEntries = null; // collected again when the entry is shown the next time
        }
        #endregion
    }
}
