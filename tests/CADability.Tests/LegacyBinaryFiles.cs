using System.Runtime.Serialization;
using System.Runtime.Serialization.Formatters.Binary;
using CADability;
using CADability.LegacyBinary;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CADability.Tests
{
    /// <summary>
    /// Helpers for the tests of files in the binary format of CADability 1.x, which the package CADability.LegacyBinary
    /// reads.
    /// </summary>
    internal static class LegacyBinaryFiles
    {
        /// <summary>
        /// Allows the BinaryFormatter for the process (.NET 5 to 8, and .NET 10 and later, where CADability.LegacyBinary brings
        /// it along), or ends the test as inconclusive where the runtime has none. Tests calling it must be [DoNotParallelize].
        /// </summary>
        public static void RequireBinaryFormatter()
        {
            AppContext.SetSwitch("System.Runtime.Serialization.EnableUnsafeBinaryFormatterSerialization", true);
            if (!BinaryProjectFormat.IsSupported) Assert.Inconclusive("this runtime has no BinaryFormatter");
        }

        /// <summary>
        /// Writes the project in the binary format as CADability 1.x did (Project.WriteToStream, which 2.0 no longer has).
        /// </summary>
        public static byte[] Write(Project project)
        {
#pragma warning disable SYSLIB0011, SYSLIB0050 // files of CADability 1.x are made for the tests of the reader
            BinaryFormatter formatter = new BinaryFormatter(null, new StreamingContext(StreamingContextStates.File, null));
            formatter.AssemblyFormat = System.Runtime.Serialization.Formatters.FormatterAssemblyStyle.Simple;
            MemoryStream stream = new MemoryStream();
            formatter.Serialize(stream, project);
#pragma warning restore SYSLIB0011, SYSLIB0050
            return stream.ToArray();
        }
    }
}
