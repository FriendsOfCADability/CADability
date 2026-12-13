using CADability.Attribute;
using CADability.GeoObject;

namespace CADability.UserInterface
{
    /// <summary>
    /// Property entry that groups the attribute properties of an <see cref="IGeoObject"/> (its colour via a
    /// <see cref="ColorSelectionProperty"/>, when the object implements <see cref="IColorDef"/>, and its layer via a
    /// <see cref="LayerSelectionProperty"/>) under one "Attributes" title. It is used by the construction actions to show
    /// the attributes of the object being constructed in the property grid.
    /// </summary>

    public class AttributesProperty : IShowPropertyImpl
    {
        private ColorSelectionProperty colorSelectProp;
        private LayerSelectionProperty layerSelectProp;
        /// <summary>
        /// Creates the attribute entries for <paramref name="o"/>: a color entry when the object implements
        /// <see cref="IColorDef"/>, and a layer entry. Both are connected to the respective property of the object via
        /// reflection.
        /// </summary>
        /// <param name="o">The object whose attributes are shown</param>
        /// <param name="frame">The frame whose project provides the color and layer lists</param>
        public AttributesProperty(IGeoObject o, IFrame frame)
        {
            IColorDef clr = o as IColorDef;
            if (clr != null)
            {
                colorSelectProp = new ColorSelectionProperty(o, "ColorDef", "GeoObject.Color", frame.Project.ColorList, ColorList.StaticFlags.allowAll);
            }
            layerSelectProp = new LayerSelectionProperty(o, StringTable.GetString("GeoObject.Layer"), frame.Project.LayerList);
            resourceIdInternal = "GeoObject.Attributes";
        }
        #region IPropertyEntry overrides
        /// <inheritdoc/>
        public override PropertyEntryType Flags => PropertyEntryType.Selectable | PropertyEntryType.GroupTitle | PropertyEntryType.HasSubEntries;
        /// <inheritdoc/>
        public override IPropertyEntry[] SubItems
        {
            get
            {
                IPropertyEntry[] res;
                if (colorSelectProp != null)
                {
                    res = new IPropertyEntry[2];
                    res[0] = colorSelectProp as IPropertyEntry;
                    res[1] = layerSelectProp as IPropertyEntry;
                }
                else
                {
                    res = new IPropertyEntry[1];
                    res[0] = layerSelectProp as IPropertyEntry;
                }
                return res;
            }
        }

        #endregion
    }
}
