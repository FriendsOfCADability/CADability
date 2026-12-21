using CADability.GeoObject;
using System.Runtime.CompilerServices;
using Path = System.IO.Path;

namespace CADability.Tests
{
    /// <summary>
    /// Regression for issue #575: many CAD systems put the solids of a part into a representation that takes part in two
    /// relationships, a SHAPE_REPRESENTATION_RELATIONSHIP and a CONSTRUCTIVE_GEOMETRY_REPRESENTATION_RELATIONSHIP to
    /// "supplemental geometry", in one representation context. Each relationship added the items of the representation to the
    /// context once more, so the root product of such a file had every solid twice.
    /// </summary>
    [TestClass]
    public class StepRepresentationRelationshipTests
    {
        private static string StepFile(string name, [CallerFilePath] string thisFile = "")
            => Path.Combine(Path.GetDirectoryName(thisFile), "Files", "Step", name);

        // issue101.stp: a single solid with 25 faces in #12, which is already rep_2 of #11=SHAPE_REPRESENTATION_RELATIONSHIP
        private const string BrepRepresentation = "#12=ADVANCED_BREP_SHAPE_REPRESENTATION('',(#14),#871);";

        private static string WriteVariant(string additionalEntities, [CallerMemberName] string name = "")
        {
            string text = File.ReadAllText(StepFile("issue101.stp")).Replace("\r\n", "\n");
            Assert.IsTrue(text.Contains(BrepRepresentation), "the fixture should contain the representation of the solid");
            string file = Path.Combine(Path.GetTempPath(), "cadability-" + name + "-" + Guid.NewGuid().ToString("N") + ".stp");
            File.WriteAllText(file, text.Replace(BrepRepresentation, BrepRepresentation + "\n" + additionalEntities));
            return file;
        }

        private static List<Solid> ImportSolids(string file, bool parallel)
        {
            // SetValue changes the BooleanProperty of the setting in place, so it is the value that has to be kept, not the object
            bool old = Settings.GlobalSettings.GetBoolValue("StepImport.Parallel", true);
            Settings.GlobalSettings.SetValue("StepImport.Parallel", parallel);
            try
            {
                Model model = Project.ReadFromFile(file, "stp").GetActiveModel();
                List<Solid> solids = new List<Solid>();
                foreach (IGeoObject go in model.AllObjects) CollectSolids(go, solids);
                return solids;
            }
            finally
            {
                Settings.GlobalSettings.SetValue("StepImport.Parallel", old);
            }
        }

        private static void CollectSolids(IGeoObject go, List<Solid> solids)
        {
            if (go is Solid solid) solids.Add(solid);
            else if (go is Block block) for (int i = 0; i < block.NumChildren; i++) CollectSolids(block.Child(i), solids);
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        [DoNotParallelize] // changes a global setting
        public void solid_in_two_relationships_is_imported_once(bool parallel)
        {
            // a second relationship of the representation of the solid, to supplemental geometry in the same context
            string file = WriteVariant(
                "#9001=CONSTRUCTIVE_GEOMETRY_REPRESENTATION_RELATIONSHIP('supplemental geometry','',#12,#9002);\n" +
                "#9002=CONSTRUCTIVE_GEOMETRY_REPRESENTATION('supplemental geometry',(#523),#871);");
            try
            {
                List<Solid> solids = ImportSolids(file, parallel);
                Assert.AreEqual(1, solids.Count, "number of solids");
                Assert.AreEqual(25, solids[0].Shells.Sum(s => s.Faces.Length), "number of faces");
            }
            finally
            {
                File.Delete(file);
            }
        }

        [TestMethod]
        [DoNotParallelize] // changes a global setting
        public void original_file_has_one_solid()
        {
            List<Solid> solids = ImportSolids(StepFile("issue101.stp"), false);
            Assert.AreEqual(1, solids.Count);
        }
    }
}
