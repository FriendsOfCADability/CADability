using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CADability.Tests
{
    /// <summary>
    /// Version 2.0 removed <c>GDI2DView</c>, the 2D view of version 1.x drawn with GDI instead of OpenGL, together with
    /// <c>Project.GdiViews</c>. Project files that contain such a view must still be read: the view is dropped, everything
    /// else stays.
    /// </summary>
    [TestClass]
    public class GDI2DViewRemovalTests
    {
        private static string CdbFile(string name, [CallerFilePath] string thisFile = "")
            => Path.Combine(Path.GetDirectoryName(thisFile), "Files", "CDB", name);

        [TestMethod]
        public void AJsonFileWithAGdiViewIsReadWithoutTheView()
        {
            JsonObject file = JsonNode.Parse(File.ReadAllText(CdbFile("pagesettings-1x-net48.cdb.json"))).AsObject();
            JsonArray entities = file["Entities"].AsArray();
            JsonObject project = entities[0].AsObject();
            Assert.AreEqual("CADability.Project", (string)project["$Type"]);
            int typeIndex = entities.Select(e => (int)e["$TypeIndex"]).Max() + 1;
            int index = entities.Count;
            // the view as CADability 1.x wrote it (GDI2DView.GetObjectData), referring to the project, its model and a projection
            string projection = (string)entities.Select(e => e.AsObject()).First(e => e["Projection"] != null)["Projection"];
            entities.Add(new JsonObject
            {
                ["$Type"] = "CADability.GDI2DView",
                ["$TypeIndex"] = typeIndex,
                ["$TypeVersion"] = 0,
                ["Project"] = "#0",
                ["Model"] = "#1",
                ["Name"] = "GDI View 1",
                ["Projection"] = projection,
                ["PaperWidth"] = new JsonObject { ["$Type"] = "Double", ["$Value"] = "297" },
                ["PaperHeight"] = new JsonObject { ["$Type"] = "Double", ["$Value"] = "210" },
                ["ShowPaper"] = true,
                ["UseDisplayOrder"] = false,
                ["VisibleLayers"] = null,
            });
            project["GdiViews"] = new JsonArray("#" + index);
            project["ActiveViewName"] = "GDI View 1";

            // written like CADability 1.x writes it: without escaping characters such as '+' (as in "Grid+Appearance")
            string json = file.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            Project read;
            using (MemoryStream stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                read = Project.ReadFromJson(stream);
            }
            Assert.IsNotNull(read);
            Assert.AreEqual(1, read.GetModelCount());
            Assert.IsTrue(read.LayoutCount > 0, "the layouts are kept");
            Assert.AreEqual(4, read.ModelViewCount, "the model views are kept");
        }

        [TestMethod]
        public void AWrittenFileStillHasTheEmptyListOfGdiViewsThatCADability1xExpects()
        {
            Project project = Project.CreateSimpleProject();
            MemoryStream written = new MemoryStream();
            project.WriteToJson(written);
            string json = Encoding.UTF8.GetString(written.ToArray());
            // CADability 1.x reads the list into Project.gdiViews and uses it without a null check, e.g. when saving
            Assert.IsTrue(json.Contains("\"GdiViews\":[]"));
            Assert.IsNotNull(Project.ReadFromJson(new MemoryStream(written.ToArray())));
        }
    }
}
