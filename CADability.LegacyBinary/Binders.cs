using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace CADability.LegacyBinary
{
    /// <summary>
    /// The binder of the first attempt to read a file. The GDI+ objects of CADability 1.x (bitmaps of pictures and
    /// icons, page settings) are read without GDI+ (issue #412), the types of CADability are taken from the loaded
    /// CADability whatever version the file names and under their current names (<see cref="RenamedTypes"/>), and everything else is left to the formatter.
    /// </summary>
    internal sealed class FirstAttemptBinder : SerializationBinder
    {
        internal static readonly FirstAttemptBinder Instance = new FirstAttemptBinder();

        public override Type BindToType(string assemblyName, string typeName)
        {
            Type substitute = RenamedTypes.LegacySubstitute(assemblyName, typeName);
            if (substitute != null) return substitute;
            if (assemblyName != null && (assemblyName == "CADability" || assemblyName.StartsWith("CADability,", StringComparison.Ordinal)))
            {
                return BinaryProjectFormat.CADabilityAssembly.GetType(OldTypeNames.ToLoadedCADability(RenamedTypes.Resolve(typeName)), false);
            }
            if (assemblyName != null && typeName != null && typeName.IndexOf("CADability,", StringComparison.Ordinal) >= 0)
            {   // e.g. a List<Face>: the generic arguments name the CADability of the file
                try
                {
                    return Type.GetType(OldTypeNames.ToLoadedCADability(RenamedTypes.Resolve(typeName)) + ", " + assemblyName, false);
                }
                catch (Exception e) when (e is System.IO.FileLoadException || e is System.IO.FileNotFoundException || e is BadImageFormatException)
                {
                    return null;
                }
            }
            return null; // the formatter's own binding
        }
    }

    /// <summary>
    /// The binder of the second attempt, for files of older versions: renamed classes, files of CONDOR, the classes the
    /// application maps with <see cref="BinaryProjectFormat.BindToType"/>, and placeholders for whatever is still unknown.
    /// </summary>
    internal sealed class OldNamesBinder : SerializationBinder
    {
        internal static readonly OldNamesBinder Instance = new OldNamesBinder();

        public override Type BindToType(string assemblyName, string typeName)
        {
            Type substitute = RenamedTypes.LegacySubstitute(assemblyName, typeName);
            if (substitute != null) return substitute;
            OldTypeNames.Rewrite(ref assemblyName, ref typeName);
            Type res = BinaryProjectFormat.CADabilityAssembly.GetType(typeName, false);
            if (res == null)
            {
                try
                {
                    res = Type.GetType(OldTypeNames.ToLoadedCADability(typeName), false);
                }
                catch (Exception e) when (e is System.IO.FileLoadException || e is System.IO.FileNotFoundException || e is BadImageFormatException)
                {
                    res = null;
                }
            }
            if (res == null) res = BinaryProjectFormat.OnBindToType(assemblyName, typeName);
            if (res == null && !typeName.StartsWith("System.", StringComparison.Ordinal))
            {
                res = typeof(UndeserializableObject);
            }
            return res;
        }
    }

    /// <summary>
    /// Placeholder for an object of a class that is not known any more. It keeps the values it was read with; it is not
    /// written again, because the name of its class is gone.
    /// </summary>
    [Serializable]
    internal class UndeserializableObject : ISerializable
    {
        private readonly Dictionary<string, object> values = new Dictionary<string, object>();

        public UndeserializableObject()
        {
        }

        protected UndeserializableObject(SerializationInfo info, StreamingContext context)
        {
            SerializationInfoEnumerator e = info.GetEnumerator();
            while (e.MoveNext())
            {
                values[e.Name] = e.Value;
            }
        }

        void ISerializable.GetObjectData(SerializationInfo info, StreamingContext context)
        {
        }
    }
}
