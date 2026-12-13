using CADability.LegacyBinary;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Path = System.IO.Path;

namespace CADability.Tests
{
    /// <summary>
    /// BoundingCube was renamed to <see cref="BoundingBox"/> in version 2.0. Files name the type, so files of 1.x
    /// have to be read as before, and files of 2.0 still name it BoundingCube, so that 1.x can read them.
    /// </summary>
    [TestClass]
    public class BoundingBoxRenameTests
    {
        private const string OldName = "CADability.BoundingCube";
        private const string NewName = "CADability.BoundingBox";

        private static string CdbFile(string name, [CallerFilePath] string thisFile = "")
            => Path.Combine(Path.GetDirectoryName(thisFile), "Files", "CDB", name);

        private static BoundingBox ABox() => new BoundingBox(1, 2, 3, 4, 5, 6);

        private static void AssertSameBox(BoundingBox expected, BoundingBox actual)
        {
            Assert.AreEqual(expected.Xmin, actual.Xmin);
            Assert.AreEqual(expected.Xmax, actual.Xmax);
            Assert.AreEqual(expected.Ymin, actual.Ymin);
            Assert.AreEqual(expected.Ymax, actual.Ymax);
            Assert.AreEqual(expected.Zmin, actual.Zmin);
            Assert.AreEqual(expected.Zmax, actual.Zmax);
        }

        [TestMethod]
        public void AJsonFileOfVersion1IsRead()
        {
            // issue66.cdb.json holds the minimal extent of its model as an object of type "CADability.BoundingCube"
            Project read = Project.ReadFromFile(CdbFile("issue66.cdb.json"), "cdb");
            Assert.IsNotNull(read);
            // The file wrote the limits of the empty box rounded to 15 digits ("1.79769313486232E+308"), which is read as
            // infinity, not as double.MaxValue. What matters here is that they are the limits of the file and not the
            // zeros of a box that could not be read.
            BoundingBox extent = read.GetActiveModel().MinExtend;
            Assert.IsTrue(extent.Xmin > 1e308 && extent.Ymin > 1e308 && extent.Zmin > 1e308);
            Assert.IsTrue(extent.Xmax < -1e308 && extent.Ymax < -1e308 && extent.Zmax < -1e308);
        }

        [TestMethod]
        public void ABinaryFileOfVersion1IsRead()
        {
            LegacyBinaryFiles.RequireBinaryFormatter();
            using (FileStream stream = File.OpenRead(CdbFile("revolution-bspline-1.9.2.cdb")))
            {
                Project read = BinaryProjectFormat.Read(stream);
                Assert.IsNotNull(read);
                Assert.IsTrue(read.GetActiveModel().MinExtend.IsEmpty);
            }
        }

        [TestMethod]
        public void ABoxIsWrittenUnderItsOldName()
        {
            Dictionary<string, object> dict = new Dictionary<string, object> { ["box"] = ABox() };
            string json = JsonSerialize.ToString(dict);
            StringAssert.Contains(json, "\"" + OldName + "\"");
            Assert.IsFalse(json.Contains(NewName), "CADability 1.x does not know the new name");

            Dictionary<string, object> read = (Dictionary<string, object>)JsonSerialize.FromString(json);
            Assert.IsInstanceOfType(read["box"], typeof(BoundingBox));
            AssertSameBox(ABox(), (BoundingBox)read["box"]);
        }

        [TestMethod]
        public void AListOfBoxesIsWrittenUnderTheOldNameAndReadBack()
        {
            Dictionary<string, object> dict = new Dictionary<string, object>
            {
                ["list"] = new List<BoundingBox> { ABox(), BoundingBox.UnitCube },
                ["array"] = new BoundingBox[] { ABox() },
            };
            string json = JsonSerialize.ToString(dict);
            Assert.IsFalse(json.Contains(NewName), "neither as the element type nor as the argument of a generic type");

            Dictionary<string, object> read = (Dictionary<string, object>)JsonSerialize.FromString(json);
            Assert.IsInstanceOfType(read["list"], typeof(List<BoundingBox>));
            List<BoundingBox> list = (List<BoundingBox>)read["list"];
            Assert.AreEqual(2, list.Count);
            AssertSameBox(ABox(), list[0]);
            AssertSameBox(BoundingBox.UnitCube, list[1]);
            Assert.IsInstanceOfType(read["array"], typeof(BoundingBox[]));
            AssertSameBox(ABox(), ((BoundingBox[])read["array"])[0]);
        }

        [TestMethod]
        [DataRow(OldName, NewName)]
        [DataRow(OldName + "[]", NewName + "[]")]
        [DataRow(OldName + "[,]", NewName + "[,]")]
        [DataRow("System.Collections.Generic.List`1[[" + OldName + ", CADability, Version=1.10.0.0, Culture=neutral, PublicKeyToken=null]]",
            "System.Collections.Generic.List`1[[" + NewName + ", CADability, Version=1.10.0.0, Culture=neutral, PublicKeyToken=null]]")]
        [DataRow("System.Collections.Generic.Dictionary`2[[System.String, mscorlib],[" + OldName + "[], CADability]]",
            "System.Collections.Generic.Dictionary`2[[System.String, mscorlib],[" + NewName + "[], CADability]]")]
        [DataRow("System.Collections.Generic.List`1[" + OldName + "]", "System.Collections.Generic.List`1[" + NewName + "]")]
        [DataRow("CADability.BoundingCubeSomethingElse", "CADability.BoundingCubeSomethingElse")]
        [DataRow("System.Collections.Generic.List`1[[CADability.GeoObject.Face, CADability]]", "System.Collections.Generic.List`1[[CADability.GeoObject.Face, CADability]]")]
        public void TheNamesAreMappedInBothDirections(string written, string current)
        {
            Assert.AreEqual(current, RenamedTypes.Resolve(written));
            Assert.AreEqual(written, RenamedTypes.NameToWrite(current));
        }

        [TestMethod]
        public void TheNameToWriteOfATypeIsItsFullNameWithTheOldName()
        {
            Assert.AreEqual(OldName, RenamedTypes.NameToWrite(typeof(BoundingBox)));
            Assert.AreEqual(OldName + "[]", RenamedTypes.NameToWrite(typeof(BoundingBox[])));
            Assert.AreEqual(typeof(List<BoundingBox>).FullName.Replace(NewName, OldName), RenamedTypes.NameToWrite(typeof(List<BoundingBox>)));
            Assert.AreEqual(typeof(GeoPoint).FullName, RenamedTypes.NameToWrite(typeof(GeoPoint)));
        }

        [TestMethod]
        public void TheOldNameIsAnErrorForTheCompiler()
        {
            Type old = typeof(BoundingBox).Assembly.GetType(OldName);
            Assert.IsNotNull(old, "the old name is kept for the hint in the compiler error");
            ObsoleteAttribute obsolete = (ObsoleteAttribute)System.Attribute.GetCustomAttribute(old, typeof(ObsoleteAttribute));
            Assert.IsNotNull(obsolete);
            Assert.IsTrue(obsolete.IsError);
            StringAssert.Contains(obsolete.Message, "BoundingBox");
        }
    }
}
