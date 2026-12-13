

namespace CADability.UserInterface
{
    /// <summary>
    /// Property entry that groups the property entries of several views (<see cref="IView"/>) of a project under one
    /// title in the property grid and provides the context menu for managing the views ("MenuId.ViewProperty").
    /// </summary>

    public class MultiViewProperty : IShowPropertyImpl
    {
        private IView[] condorViews;
        private IFrame frame;
        private IPropertyEntry[] subEntries;
        /// <summary>
        /// Creates the entry for the given views; their property entries (<see cref="IView.GetShowProperties(IFrame)"/>)
        /// become the sub entries.
        /// </summary>
        /// <param name="condorViews">The views to show</param>
        /// <param name="frame">The frame the views belong to; its project handles the context menu</param>
        public MultiViewProperty(IView[] condorViews, IFrame frame)
        {
            this.condorViews = condorViews;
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
                if (condorViews.Length > 0) flags |= PropertyEntryType.HasSubEntries;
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
                    subEntries = new IPropertyEntry[condorViews.Length];
                    for (int i = 0; i < condorViews.Length; ++i)
                    {
                        subEntries[i] = condorViews[i].GetShowProperties(frame);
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
