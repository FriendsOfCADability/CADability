using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace CADability
{
    /// <summary>
    /// Classes that have been renamed since files were written which contain them.
    /// <para>
    /// A project file records the type of every object it holds by name, so renaming a class would make every
    /// existing file containing one unreadable - which is why class names tend to ossify. This table is what
    /// keeps them free to change: the reader looks up the name it found in the file and gets the name the
    /// class has today. Renaming a serialized class is then two steps, the rename itself and one line here.
    /// </para>
    /// <para>
    /// Both readers use it, so one entry covers both formats: <see cref="JsonSerialize"/> for the current one
    /// and the serialization binder of the package CADability.LegacyBinary for the old binary one. That binder has been
    /// doing the same thing by hand since the Condor days - it still maps Condor.* onto CADability.* and the
    /// attribute classes into their namespace - and those entries are deliberately left where they are rather
    /// than moved here, because they also rewrite the assembly name, which this table does not do.
    /// </para>
    /// <para>
    /// An entry is forever: a file written years ago is still read, so nothing here may be removed, only
    /// added. Renaming a class that is already in the table means CHANGING the value of its entry, never
    /// adding a second one - the lookup is a single step and does not follow chains.
    /// </para>
    /// <para>
    /// A rename may also keep the old name in the files that are written (<see cref="NameToWrite(Type)"/>), so that
    /// older versions, which know only the old name, can still read them.
    /// </para>
    /// </summary>
    public static class RenamedTypes
    {
        private static readonly Dictionary<string, string> renamed = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // version 2.0: an axis aligned box, not a cube
            ["CADability.BoundingCube"] = "CADability.BoundingBox",
            // version 2.0: the kernel does not reference System.Drawing.Common, the style of a text is a substitute
            ["System.Drawing.FontStyle"] = "CADability.Substitutes.FontStyle",
            // The renames of ShapeIt (SweptCircle -> SweptCircleSurface, the nested ProjectedCurve of
            // InterpolatedDualSurfaceCurve -> ProjectedCurve) concern files of ShapeIt only, which CADability does not read.
            // CADability keeps InterpolatedDualSurfaceCurve.ProjectedCurve as a class of its own, which version 1.9.2 reads.
        };

        /// <summary>
        /// Classes that are written with their old name, so that files of this version can still be read by versions
        /// that know only the old name. The reverse of entries of <see cref="renamed"/>; an entry can be removed once
        /// the versions that need it are no longer in use.
        /// </summary>
        private static readonly Dictionary<string, string> writtenAs = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // CADability 1.x reads BoundingCube only
            ["CADability.BoundingBox"] = "CADability.BoundingCube",
            // CADability 1.x knows the style of a text only as System.Drawing.FontStyle (a Text writes the plain value name,
            // this applies where the type name is written)
            ["CADability.Substitutes.FontStyle"] = "System.Drawing.FontStyle",
        };

        /// <summary>
        /// A full type name inside a type name: the name itself, an element type, or the argument of a generic type
        /// ("Dictionary`2[[CADability.BoundingCube, CADability, Version=...],[...]]"). It starts at the beginning or after
        /// "[" and ends before ",", "[" or "]" or at the end.
        /// </summary>
        private static readonly Regex nameInTypeName = new Regex(@"(?<=^|\[)[^\[\],]+?(?=[,\[\]]|$)", RegexOptions.CultureInvariant);

        /// <summary>
        /// The name <paramref name="typeName"/> stands for today, or the name itself when it was never
        /// renamed. Arrays of a renamed class and the arguments of generic types are mapped as well
        /// ("List`1[[CADability.BoundingCube, CADability, ...]]" becomes "List`1[[CADability.BoundingBox, CADability, ...]]").
        /// </summary>
        public static string Resolve(string typeName)
        {
            if (string.IsNullOrEmpty(typeName) || renamed.Count == 0) return typeName;
            if (renamed.TryGetValue(typeName, out string current)) return current;
            return Replace(typeName, renamed);
        }

        /// <summary>
        /// The name under which <paramref name="type"/> is written into a file: its <see cref="Type.FullName"/>, where a
        /// class that keeps its old name in files (BoundingBox as BoundingCube, for CADability 1.x) is given that name,
        /// also as the element type of an array or as the argument of a generic type. <see cref="Resolve(string)"/> maps it
        /// back when reading.
        /// </summary>
        public static string NameToWrite(Type type)
        {
            return type == null ? null : NameToWrite(type.FullName);
        }

        /// <summary>
        /// The name under which the type named <paramref name="typeName"/> (as <see cref="Type.FullName"/> or
        /// <see cref="Type.ToString"/> give it) is written into a file, see <see cref="NameToWrite(Type)"/>.
        /// </summary>
        public static string NameToWrite(string typeName)
        {
            if (string.IsNullOrEmpty(typeName) || writtenAs.Count == 0) return typeName;
            if (writtenAs.TryGetValue(typeName, out string old)) return old;
            return Replace(typeName, writtenAs);
        }

        private static string Replace(string typeName, Dictionary<string, string> names)
        {
            if (typeName.IndexOfAny(new char[] { '[', '*', '&' }) < 0) return typeName;
            return nameInTypeName.Replace(typeName, m =>
            {
                // a pointer or a reference: the suffix is not part of the name
                string name = m.Value.TrimEnd('*', '&');
                return names.TryGetValue(name, out string mapped) ? mapped + m.Value.Substring(name.Length) : m.Value;
            });
        }

        /// <summary>
        /// The type that reads a GDI+ object of a file of CADability 1.x without GDI+ (issue #412): a bitmap of a picture or
        /// an icon is read as its image file bytes, the page settings with all their parts as the values a
        /// <see cref="PageSetup"/> is made of. Both readers use it: <see cref="JsonSerialize"/> and the binary reader of the
        /// package CADability.LegacyBinary.
        /// </summary>
        /// <param name="assemblyName">The assembly named in the file, or null when the file names none. When it is given, only
        /// the types of System.Drawing are substituted.</param>
        /// <param name="typeName">The full name of the type as recorded in the file</param>
        /// <returns>The type to read the object as, or null when the type is not substituted</returns>
        public static Type LegacySubstitute(string assemblyName, string typeName)
        {
            if (typeName == null) return null;
            if (assemblyName != null && !assemblyName.StartsWith("System.Drawing", StringComparison.Ordinal)) return null;
            if (LegacyImageData.IsGdiImageType(typeName)) return typeof(LegacyImageData);
            if (LegacyPrintingData.IsPrintingType(typeName)) return typeof(LegacyPrintingData);
            return null;
        }

        /// <summary>
        /// Adds a rename. For the classes of CADability itself the table above is the place; this is for an
        /// assembly built on top of it which serializes classes of its own and renames one of them.
        /// </summary>
        /// <param name="oldName">the full name as it appears in files already written</param>
        /// <param name="newName">the full name the class has now</param>
        public static void Add(string oldName, string newName)
        {
            if (string.IsNullOrEmpty(oldName)) throw new ArgumentNullException(nameof(oldName));
            if (string.IsNullOrEmpty(newName)) throw new ArgumentNullException(nameof(newName));
            if (renamed.TryGetValue(oldName, out string existing) && existing != newName)
                throw new ArgumentException($"'{oldName}' is already mapped onto '{existing}', it cannot also "
                    + $"be mapped onto '{newName}'. A name stands for one class.", nameof(oldName));
            renamed[oldName] = newName;
        }
    }
}
