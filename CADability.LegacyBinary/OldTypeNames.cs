using System;
using System.Text.RegularExpressions;

namespace CADability.LegacyBinary
{
    /// <summary>
    /// The type names of binary files whose classes have been renamed or moved since: CONDOR, the predecessor of
    /// CADability, wrote "Condor.*" in the assembly "Condor", and the attribute classes were later moved into the
    /// namespace <c>CADability.Attribute</c>. Renames recorded in <see cref="RenamedTypes"/> apply as well.
    /// </summary>
    internal static class OldTypeNames
    {
        /// <summary>
        /// A reference to the CADability assembly inside a type name, with its version, culture and key, as the
        /// BinaryFormatter writes them, also into the arguments of generic types.
        /// </summary>
        private static readonly Regex cadabilityReference = new Regex(
            @"\bCADability, Version=[^,\]]+(, Culture=[^,\]]+)?(, PublicKeyToken=[^,\]]+)?",
            RegexOptions.CultureInvariant);

        /// <summary>
        /// Replaces the references to CADability inside <paramref name="typeName"/> by the CADability that is loaded.
        /// A file names the exact version it was written with, and .NET Framework loads a strong named assembly only
        /// in that version: every attempt fails with a FileLoadException before the formatter falls back on the simple
        /// name, which makes reading slow, and under a debugger every one of these exceptions is reported.
        /// </summary>
        internal static string ToLoadedCADability(string typeName)
        {
            if (typeName == null || typeName.IndexOf("CADability,", StringComparison.Ordinal) < 0) return typeName;
            return cadabilityReference.Replace(typeName, BinaryProjectFormat.CADabilityAssembly.FullName);
        }

        /// <summary>
        /// Maps the names of classes that have been renamed or moved since the file was written onto their current names.
        /// </summary>
        internal static void Rewrite(ref string assemblyName, ref string typeName)
        {
            // classes renamed since the file was written: the same table the json reader uses, so a rename is entered
            // once and both formats can still be read
            typeName = RenamedTypes.Resolve(typeName);
            // files of CONDOR
            if (typeName.StartsWith("Condor."))
            {
                typeName = typeName.Replace("Condor.", "CADability.");
            }
            if (assemblyName.StartsWith("Condor"))
            {
                assemblyName = assemblyName.Replace("Condor", "CADability");
            }
            if (typeName.StartsWith("CADability.DimensionStyle"))
            {
                typeName = typeName.Replace("CADability.DimensionStyle", "CADability.Attribute.DimensionStyle");
            }
            if (typeName.StartsWith("CADability.HatchStyle"))
            {
                typeName = typeName.Replace("CADability.HatchStyle", "CADability.Attribute.HatchStyle");
            }
            if (typeName.StartsWith("CADability.LineWidth"))
            {
                typeName = typeName.Replace("CADability.LineWidth", "CADability.Attribute.LineWidth");
            }
            if (typeName.StartsWith("CADability.LinePattern"))
            {
                typeName = typeName.Replace("CADability.LinePattern", "CADability.Attribute.LinePattern");
            }
            if (typeName.StartsWith("CADability.Filter"))
            {
                typeName = typeName.Replace("CADability.Filter", "CADability.Attribute.Filter");
            }

            switch (typeName)
            {
                case "CADability.Layout+Patch": // a private nested class that was moved out
                    typeName = "CADability.LayoutPatch";
                    break;
                case "CADability.GeoObjectList":
                    typeName = "CADability.GeoObject.GeoObjectList";
                    break;
                case "CADability.ColorList":
                    typeName = "CADability.Attribute.ColorList";
                    break;
                case "CADability.LayerList":
                    typeName = "CADability.Attribute.LayerList";
                    break;
                case "CADability.LineWidthList":
                    typeName = "CADability.Attribute.LineWidthList";
                    break;
                case "CADability.LinePatternList":
                    typeName = "CADability.Attribute.LinePatternList";
                    break;
                case "CADability.HatchStyleList":
                    typeName = "CADability.Attribute.HatchStyleList";
                    break;
                case "CADability.DimensionStyleList":
                    typeName = "CADability.Attribute.DimensionStyleList";
                    break;
                case "CADability.StyleList":
                    typeName = "CADability.Attribute.StyleList";
                    break;
                case "CADability.ColorDef":
                    typeName = "CADability.Attribute.ColorDef";
                    break;
                case "CADability.Layer":
                    typeName = "CADability.Attribute.Layer";
                    break;
                case "CADability.LineWidth":
                    typeName = "CADability.Attribute.LineWidth";
                    break;
                case "CADability.LinePattern":
                    typeName = "CADability.Attribute.LinePattern";
                    break;
                case "CADability.HatchStyle":
                    typeName = "CADability.Attribute.HatchStyle";
                    break;
                case "CADability.DimensionStyle":
                    typeName = "CADability.Attribute.DimensionStyle";
                    break;
                case "CADability.Style":
                    typeName = "CADability.Attribute.Style";
                    break;
                case "CADability.ColorDef+ColorSource":
                    typeName = "CADability.Attribute.ColorDef+ColorSource";
                    break;
                case "CADability.LinePattern+Scaling":
                    typeName = "CADability.Attribute.LinePattern+Scaling";
                    break;
                case "CADability.ICurve":
                    typeName = "CADability.GeoObject.ICurve";
                    break;
                case "CADability.Attribute.HatchStyleContour+HoleMode":
                    typeName = "CADability.Attribute.HatchStyleContour+EHoleMode";
                    break;
            }
        }
    }
}
