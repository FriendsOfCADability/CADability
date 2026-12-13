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
    /// The BinaryFormatter exists on .NET Framework, and on .NET 5 to 8 only when the application allows it with
    /// <c>&lt;EnableUnsafeBinaryFormatterSerialization&gt;true&lt;/EnableUnsafeBinaryFormatterSerialization&gt;</c>.
    /// .NET 9 and later do not have it any more: there reading throws a <see cref="BinaryFormatNotSupportedException"/>,
    /// and the files have to be converted with an application on .NET Framework, by reading them and writing them with
    /// <see cref="Project.WriteToFile(string)"/>. <see cref="IsSupported"/> tells whether the runtime can read them.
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
        private static string converterPath;

        internal static readonly Assembly CADabilityAssembly = typeof(Project).Assembly;

        /// <summary>
        /// Makes <see cref="Project.ReadFromFile(string)"/> and <see cref="Project.ReadFromFile(string, string)"/> with
        /// the format "cdb" read binary files with this package. Without it they throw a
        /// <see cref="BinaryFormatNotSupportedException"/> for a binary file. Calling it again does no harm.
        /// </summary>
        public static void Register()
        {
            Project.LegacyBinaryReader = ReadFile;
        }

        /// <summary>
        /// True if the runtime has a BinaryFormatter that may be used: always on .NET Framework, on .NET 5 to 8 when the
        /// application allows it (EnableUnsafeBinaryFormatterSerialization), never on .NET 9 and later.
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
            try
            {
                return ReadStream(stream);
            }
            catch (OldVersionException)
            {
                return null;
            }
        }

        internal static Type OnBindToType(string assemblyName, string typeName)
        {
            return BindToType?.Invoke(assemblyName, typeName);
        }

        /// <summary>
        /// The reader <see cref="Register"/> gives to <see cref="Project.LegacyBinaryReader"/>: like <see cref="Read"/>, and
        /// a file of a very old version that cannot be read is converted with "cdbFixFw2.exe" when there is one.
        /// </summary>
        private static Project ReadFile(Stream stream, string fileName)
        {
            EnsureSupported();
            try
            {
                return ReadStream(stream);
            }
            catch (OldVersionException)
            {
                if (fileName == null) return null;
                stream.Dispose(); // the converter rewrites the file
                return ConvertAndRead(fileName);
            }
        }

        private static void EnsureSupported()
        {
            if (supported) return;
            try
            {
                new BinaryFormatter().Serialize(Stream.Null, 1);
                supported = true; // a failure is not remembered: the application may still allow the BinaryFormatter
            }
            catch (NotSupportedException e) // PlatformNotSupportedException on .NET 9 and later
            {
                throw new BinaryFormatNotSupportedException(null,
                    "This runtime has no BinaryFormatter, which is needed to read the binary format of CADability 1.x: "
                    + "it was removed in .NET 9 and must be allowed with EnableUnsafeBinaryFormatterSerialization on .NET 5 to 8. "
                    + "Convert the file with an application on .NET Framework.", e);
            }
        }

        /// <summary>
        /// Reads the project. A file that cannot be read with the current type names is read again with the names of
        /// older versions; if that fails as well in a way that points to a very old file, <see cref="OldVersionException"/>
        /// is thrown.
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
                if (ex.Message.Contains("CompareInfo") || ex is ArgumentNullException || ex is ArgumentOutOfRangeException
                    || ex is OverflowException || ex is SerializationException || ex is FileLoadException)
                {
                    throw new OldVersionException(ex);
                }
                return null;
            }
        }

        /// <summary>
        /// Files of very old versions were converted by the separate program "cdbFixFw2.exe", searched for in the directory
        /// of CADability and below. It rewrites the file, which is read again and then written in the JSON format.
        /// </summary>
        private static Project ConvertAndRead(string fileName)
        {
            if (converterPath == null)
            {
                string directory = Path.GetDirectoryName(CADabilityAssembly.Location);
                if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return null;
                string[] files = Directory.GetFiles(directory, "cdbFixFw2.exe", SearchOption.AllDirectories);
                if (files.Length == 0) return null;
                converterPath = files[0];
            }
            using (Process process = Process.Start(converterPath, "\"" + fileName + "\""))
            {
                if (process == null) return null;
                process.WaitForExit();
                if (process.ExitCode != 0) return null;
            }
            Project res;
            using (FileStream stream = File.Open(fileName, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                BinaryFormatter formatter = new BinaryFormatter { Binder = OldNamesBinder.Instance };
                formatter.AssemblyFormat = System.Runtime.Serialization.Formatters.FormatterAssemblyStyle.Simple;
                try
                {
                    res = (Project)formatter.Deserialize(stream);
                }
                catch (Exception e) when (!(e is OutOfMemoryException || e is ThreadAbortException))
                {
                    return null;
                }
            }
            // written again right away: the converted objects refer to the wrong assembly
            if (res != null) res.WriteToFile(fileName);
            return res;
        }

        /// <summary>
        /// The file is probably of a very old version and has to be converted.
        /// </summary>
        private sealed class OldVersionException : Exception
        {
            public OldVersionException(Exception innerException)
                : base("probably old version cdb file, must be converted", innerException)
            {
            }
        }
    }
}
