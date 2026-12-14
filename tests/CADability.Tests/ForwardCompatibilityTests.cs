using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CADability.Tests
{
    /// <summary>
    /// Fixes made while preparing version 2.0 that 1.x needs as well: reading a file that contains a CADability type this
    /// version does not know (a newer or a removed one), and the default name of a new animated view.
    /// </summary>
    [TestClass]
    public class ForwardCompatibilityTests
    {
        private static string CdbFile(string name, [CallerFilePath] string thisFile = "")
            => Path.Combine(Path.GetDirectoryName(thisFile)!, "Files", "CDB", name);

        /// <summary>
        /// CADability writes its own types without an assembly name. For such a type that does not exist in this version the
        /// reader threw an ArgumentNullException (it looked the missing assembly name up); it is read as an unknown type
        /// now, like the types of other assemblies, and the rest of the file is read.
        /// </summary>
        [TestMethod]
        public void AJsonFileWithAnUnknownCADabilityTypeIsRead()
        {
            JsonObject file = JsonNode.Parse(File.ReadAllText(CdbFile("pagesettings-1x-net48.cdb.json")))!.AsObject();
            JsonArray entities = file["Entities"]!.AsArray();
            Assert.AreEqual("CADability.Project", (string?)entities[0]!["$Type"]);
            int typeIndex = entities.Select(e => (int)e!["$TypeIndex"]!).Max() + 1;
            entities.Add(new JsonObject
            {
                ["$Type"] = "CADability.ATypeOfANewerVersion",
                ["$TypeIndex"] = typeIndex,
                ["$TypeVersion"] = 0,
                ["Name"] = "unknown",
            });

            // written like CADability writes it: without escaping characters such as '+' (as in "Grid+Appearance")
            string json = file.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            Project read;
            using (MemoryStream stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                read = Project.ReadFromJson(stream);
            }
            Assert.IsNotNull(read);
            Assert.AreEqual(1, read.GetModelCount());
            Assert.IsTrue(read.LayoutCount > 0, "the layouts are kept");
        }

        /// <summary>
        /// When the default name of a new animated view was taken, the next name had the pattern of the GDI views.
        /// </summary>
        [TestMethod]
        public void ANewAnimatedViewGetsTheNextAnimatedViewName()
        {
            Project project = Project.CreateSimpleProject();
            // the constructor reads its colours from the main frame, which the tests do not have; only the name matters here
            AnimatedView first = (AnimatedView)RuntimeHelpers.GetUninitializedObject(typeof(AnimatedView));
            first.Name = project.GetNewAnimatedViewName();
            project.AnimatedViews.Add(first);

            string second = project.GetNewAnimatedViewName();

            Assert.AreEqual(UserInterface.StringTable.GetFormattedString("AnimatedView.Default.Name", 1), first.Name);
            Assert.AreEqual(UserInterface.StringTable.GetFormattedString("AnimatedView.Default.Name", 2), second);
        }
    }
}
