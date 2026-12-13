using CADability.GeoObject;
using CADability.LegacyBinary;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Runtime.CompilerServices;
using Path = System.IO.Path;

namespace CADability.Tests
{
    /// <summary>
    /// CADability reads only its JSON format; files in the binary format of CADability 1.x are read by the package
    /// CADability.LegacyBinary, which <see cref="Project.ReadFromFile(string)"/> uses once it is registered.
    /// </summary>
    [TestClass]
    [DoNotParallelize] // Project.LegacyBinaryReader is static, and the BinaryFormatter is enabled for the process
    public class LegacyBinaryPackageTests
    {
        private static string CdbFile(string name, [CallerFilePath] string thisFile = "")
            => Path.Combine(Path.GetDirectoryName(thisFile)!, "Files", "CDB", name);

        [TestMethod]
        public void ABinaryFileIsNotReadWithoutThePackage()
        {
            Func<Stream, string, Project> registered = Project.LegacyBinaryReader;
            Project.LegacyBinaryReader = null;
            try
            {
                string file = CdbFile("revolution-bspline-1.9.2.cdb");
                BinaryFormatNotSupportedException e = Assert.ThrowsException<BinaryFormatNotSupportedException>(() => Project.ReadFromFile(file, "cdb"));
                Assert.AreEqual(file, e.FileName);
                StringAssert.Contains(e.Message, "CADability.LegacyBinary");
            }
            finally
            {
                Project.LegacyBinaryReader = registered;
            }
        }

        [TestMethod]
        public void ABinaryFileIsReadOnceThePackageIsRegistered()
        {
            LegacyBinaryFiles.RequireBinaryFormatter();
            Func<Stream, string, Project> registered = Project.LegacyBinaryReader;
            try
            {
                BinaryProjectFormat.Register();
                string file = CdbFile("revolution-bspline-1.9.2.cdb");
                Project read = Project.ReadFromFile(file, "cdb");
                Assert.IsNotNull(read);
                Assert.AreEqual(1, read.GetActiveModel().AllObjects.OfType<Solid>().Count());
                Assert.AreEqual(file, read.FileName);
            }
            finally
            {
                Project.LegacyBinaryReader = registered;
            }
        }

        [TestMethod]
        public void AJsonFileNeedsNoPackage()
        {
            Func<Stream, string, Project> registered = Project.LegacyBinaryReader;
            Project.LegacyBinaryReader = null;
            try
            {
                Project read = Project.ReadFromFile(CdbFile("revolution-bspline-1.9.2.cdb.json"), "cdb");
                Assert.AreEqual(1, read.GetActiveModel().AllObjects.OfType<Solid>().Count());
            }
            finally
            {
                Project.LegacyBinaryReader = registered;
            }
        }

        [TestMethod]
        public void ABinaryFileOfTheJsonContentReadsTheSame()
        {
            // a binary file is read with the loaded CADability, whatever version it names
            LegacyBinaryFiles.RequireBinaryFormatter();
            Project json = Project.ReadFromFile(CdbFile("pictures-1x-net48.cdb.json"), "cdb");
            Project binary;
            using (FileStream stream = File.OpenRead(CdbFile("pictures-1x-net48.cdb")))
            {
                binary = BinaryProjectFormat.Read(stream);
            }
            Assert.IsNotNull(binary);
            CollectionAssert.AreEqual(
                json.GetActiveModel().AllObjects.Select(o => o.GetType().Name).ToList(),
                binary.GetActiveModel().AllObjects.Select(o => o.GetType().Name).ToList());
        }

        [TestMethod]
        public void ThePackageHasTheVersionOfCADability()
        {
            Assert.AreEqual(typeof(Project).Assembly.GetName().Version, typeof(BinaryProjectFormat).Assembly.GetName().Version);
        }
    }
}
