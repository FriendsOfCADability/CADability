namespace CADability.UserInterface
{
    /// <summary>
    /// A separator entry for the property page (tree view): it is displayed as a separator line and has neither a
    /// label, nor a value, nor sub entries.
    /// </summary>

    public class SeparatorProperty : PropertyEntryImpl
    {
        /// <summary>
        /// Creates the separator.
        /// </summary>
        /// <param name="resourceId">Resource id identifying the entry; a separator normally displays no text</param>
        public SeparatorProperty(string resourceId)
        {
            base.resourceIdInternal = resourceId;
        }
        #region IPropertyEntry Members
        /// <inheritdoc/>
        public override PropertyEntryType Flags
        {
            get
            {
                PropertyEntryType flags = (PropertyEntryType)0;
                flags |= PropertyEntryType.Separator;
                return flags;
            }
        }
        #endregion
    }
}
