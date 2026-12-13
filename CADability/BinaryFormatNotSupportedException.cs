using System;

namespace CADability
{
    /// <summary>
    /// Thrown when a project file in the binary format of CADability 1.x is to be read, but cannot be: CADability reads
    /// only its JSON format, and the binary format needs the package CADability.LegacyBinary, registered with
    /// <c>CADability.LegacyBinary.BinaryProjectFormat.Register()</c>, and a runtime with the BinaryFormatter (.NET Framework,
    /// or .NET 5 to 8 and .NET 10 and later with EnableUnsafeBinaryFormatterSerialization). The file is not changed; reading
    /// it where that is available and writing it with <see cref="Project.WriteToFile(string)"/> converts it.
    /// </summary>
    public class BinaryFormatNotSupportedException : NotSupportedException
    {
        /// <summary>
        /// Creates the exception.
        /// </summary>
        /// <param name="fileName">The name of the file, null when a stream was read</param>
        /// <param name="message">The reason</param>
        /// <param name="innerException">The exception of the runtime, e.g. a <see cref="PlatformNotSupportedException"/>, or null</param>
        public BinaryFormatNotSupportedException(string fileName, string message, Exception innerException)
            : base(message, innerException)
        {
            FileName = fileName;
        }

        /// <summary>
        /// The name of the file, null when a stream was read.
        /// </summary>
        public string FileName { get; }
    }
}
