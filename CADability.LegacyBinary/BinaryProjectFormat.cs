using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Formatters.Binary;
using System.Threading;

namespace CADability.LegacyBinary
{
    /// <summary>
    /// Reads project files (cdb) in the binary format of CADability 1.x, which were written with the
    /// <see cref="BinaryFormatter"/>. CADability itself reads and writes only its JSON format. Call <see cref="Register"/>
    /// once at the start of the application, then <see cref="Project.ReadFromFile(string)"/> opens binary files as well;
    /// or read a stream with <see cref="Read(Stream)"/>.
    /// <para>
    /// The BinaryFormatter is part of .NET Framework. .NET 5 to 8 have it as well, and on .NET 10 and later this package
    /// brings it along (the compatibility package System.Runtime.Serialization.Formatters), but there it works only when
    /// the application allows it with
    /// <c>&lt;EnableUnsafeBinaryFormatterSerialization&gt;true&lt;/EnableUnsafeBinaryFormatterSerialization&gt;</c>.
    /// Elsewhere, e.g. on .NET 9, reading throws a <see cref="BinaryFormatNotSupportedException"/>.
    /// <see cref="IsSupported"/> tells whether the runtime can read them. Reading a file and writing it with
    /// <see cref="Project.WriteToFile(string)"/> converts it to the JSON format, which needs none of this.
    /// </para>
    /// <para>
    /// Deserializing with the BinaryFormatter can run code chosen by the author of the file. Read only files you trust.
    /// </para>
    /// </summary>
    public static class BinaryProjectFormat
    {
        /// <summary>
        /// Delegate of <see cref="BindToType"/>.
        /// </summary>
        /// <param name="assemblyName">The name of the assembly as recorded in the file</param>
        /// <param name="typeName">The full name of the type as recorded in the file</param>
        /// <returns>The type to read the object as, or null if the delegate does not know the type</returns>
        public delegate Type BindToTypeDelegate(string assemblyName, string typeName);

        /// <summary>
        /// Called when a type named in a file cannot be found, e.g. a class of the application that has been renamed or
        /// removed since. Return the type of an object that can be deserialized from the data, or null. This replaces
        /// <c>Project.BindToTypeEvent</c> of CADability 1.x.
        /// </summary>
        public static event BindToTypeDelegate BindToType;

        private static volatile bool supported;

        internal static readonly Assembly CADabilityAssembly = typeof(Project).Assembly;

        /// <summary>
        /// Makes <see cref="Project.ReadFromFile(string)"/> and <see cref="Project.ReadFromFile(string, string)"/> with
        /// the format "cdb" read binary files with this package. Without it they throw a
        /// <see cref="BinaryFormatNotSupportedException"/> for a binary file. Calling it again does no harm.
        /// </summary>
        public static void Register()
        {
            Project.LegacyBinaryReader = (stream, fileName) => Read(stream);
        }

        /// <summary>
        /// True if the runtime has a BinaryFormatter that may be used: always on .NET Framework, on .NET 5 to 8 and on
        /// .NET 10 and later when the application allows it (EnableUnsafeBinaryFormatterSerialization), never on .NET 9.
        /// </summary>
        public static bool IsSupported
        {
            get
            {
                try
                {
                    EnsureSupported();
                    return true;
                }
                catch (BinaryFormatNotSupportedException)
                {
                    return false;
                }
            }
        }

        /// <summary>
        /// Reads a project in the binary format of CADability 1.x from the stream, which must be positioned at the start of
        /// the project.
        /// </summary>
        /// <param name="stream">The stream to read from</param>
        /// <returns>The project, or null if the stream does not contain a project that can be read</returns>
        /// <exception cref="BinaryFormatNotSupportedException">The runtime has no BinaryFormatter, see <see cref="IsSupported"/></exception>
        public static Project Read(Stream stream)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            EnsureSupported();
            return ReadStream(stream);
        }

        internal static Type OnBindToType(string assemblyName, string typeName)
        {
            return BindToType?.Invoke(assemblyName, typeName);
        }

        private static void EnsureSupported()
        {
            if (supported) return;
            try
            {
                new BinaryFormatter().Serialize(Stream.Null, 1);
                supported = true; // a failure is not remembered: the application may still allow the BinaryFormatter
            }
            catch (NotSupportedException e) // PlatformNotSupportedException where it is missing or not allowed
            {
                throw new BinaryFormatNotSupportedException(null,
                    "The BinaryFormatter, which is needed to read the binary format of CADability 1.x, is not available: "
                    + "the application has to allow it with EnableUnsafeBinaryFormatterSerialization (on .NET 5 to 8, and on "
                    + ".NET 10 and later, where CADability.LegacyBinary brings it along); .NET 9 has none. "
                    + "Reading the file and writing it again converts it to the JSON format.", e);
            }
        }

        /// <summary>
        /// Reads the project. A file that cannot be read with the current type names is read again with the names of
        /// older versions; null if that fails as well.
        /// </summary>
        private static Project ReadStream(Stream stream)
        {
            long startPosition = stream.Position;
            BinaryFormatter formatter = new BinaryFormatter { Binder = FirstAttemptBinder.Instance };
            try
            {
                return (Project)formatter.Deserialize(stream);
            }
            catch (TargetInvocationException e) when (e.InnerException is ProjectSerializationException)
            {   // the constructor of an object refused the file, e.g. one written by a newer version
                return null;
            }
            catch (ProjectSerializationException)
            {
                return null;
            }
            catch (Exception e) when (!(e is OutOfMemoryException || e is ThreadAbortException))
            {
                Trace.WriteLine("CADability.LegacyBinary: first attempt failed, reading with the old type names: " + e.Message);
            }
            formatter = new BinaryFormatter { Binder = OldNamesBinder.Instance };
            try
            {
                stream.Position = startPosition;
                return (Project)formatter.Deserialize(stream);
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException || ex is ThreadAbortException))
            {
                Trace.WriteLine("CADability.LegacyBinary: the file cannot be read: " + ex.Message);
                return null;
            }
        }
    }
}
