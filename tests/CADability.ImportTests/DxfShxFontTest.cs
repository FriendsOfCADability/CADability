using System.IO;
using System.Linq;
using ACadSharp.Tables;
using CADability.GeoObject;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CADability.ImportTests
{
    /// <summary>
    /// Texts of a DXF file in an SHX font (txt, romans, ...) are drawn with the stroke fonts of CADability, and a text in a
    /// stroke font is written with the SHX font it stands for, so that other programs show it with their SHX font.
    /// </summary>
    [TestClass]
    public class DxfShxFontTest
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public void a_text_in_txt_shx_is_a_stroke_text_with_the_height_of_its_capitals()
        {
            ACadSharp.CadDocument doc = new ACadSharp.CadDocument();
            TextStyle style = new TextStyle("SLDTEXTSTYLE1") { Filename = "txt.shx" };
            doc.TextStyles.Add(style);
            doc.Entities.Add(new ACadSharp.Entities.TextEntity { Value = "HELLO", Height = 2.5, Style = style });
            string file = TestContext.TestName + ".dxf";
            using (ACadSharp.IO.DxfWriter writer = new ACadSharp.IO.DxfWriter(file, doc, false)) writer.Write();

            Text text = Project.ReadFromFile(file, "dxf").GetActiveModel().AllObjects.OfType<Text>().Single();
            Assert.AreEqual("txt", text.Font);
            Assert.IsTrue(text.IsStrokeFont);
            var ext = text.GetOutline().GetExtent();
            Assert.AreEqual(2.5, ext.Ymax - ext.Ymin, 1e-6, "the DXF height is the height of the capitals");
            Assert.IsTrue(text.GetOutline().All(go => go is Polyline || go is Line), "lines, not outlines");
        }

        [TestMethod]
        public void a_text_in_a_stroke_font_is_written_with_its_shx_font()
        {
            foreach ((string font, string shx) in new[] { ("txt", "txt.shx"), ("ROMANS.SHX", "ROMANS.shx"), (StrokeFonts.Duplex, "romand.shx"), (StrokeFonts.Simplex, "romans.shx") })
            {
                Text text = Text.Construct();
                text.Font = font;
                text.TextString = "HELLO";
                text.Location = new GeoPoint(5, 7, 0);
                text.LineDirection = GeoVector.XAxis;
                text.GlyphDirection = GeoVector.YAxis;
                text.TextSize = 3.2;
                Project project = Project.CreateSimpleProject();
                project.GetModel(0).Add(text);
                string file = TestContext.TestName + ".dxf";
                Assert.IsTrue(project.Export(file, "dxf"));

                ACadSharp.CadDocument doc;
                using (ACadSharp.IO.DxfReader reader = new ACadSharp.IO.DxfReader(file)) doc = reader.Read();
                ACadSharp.Entities.TextEntity written = doc.Entities.OfType<ACadSharp.Entities.TextEntity>().Single();
                Assert.AreEqual(shx, written.Style.Filename, font);
                Assert.AreEqual(3.2 * 21.0 / 32.0, written.Height, 1e-9, font + ": the height of the capitals");

                Text back = Project.ReadFromFile(file, "dxf").GetActiveModel().AllObjects.OfType<Text>().Single();
                Assert.IsTrue(back.IsStrokeFont, font);
                Assert.AreEqual(3.2, back.TextSize, 1e-9, font);
            }
        }
    }
}
