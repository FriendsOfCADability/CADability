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

        private Text[] Import(ACadSharp.CadDocument doc)
        {
            string file = TestContext.TestName + ".dxf";
            using (ACadSharp.IO.DxfWriter writer = new ACadSharp.IO.DxfWriter(file, doc, false)) writer.Write();
            return Project.ReadFromFile(file, "dxf").GetActiveModel().AllObjects.OfType<Text>().ToArray();
        }

        [TestMethod]
        public void the_small_letters_of_the_font_gdt_in_an_mtext_are_the_symbols_it_shows()
        {
            // as SolidWorks writes the depth of a hole: the symbol in a group with the font gdt, the rest in the style font
            ACadSharp.CadDocument doc = new ACadSharp.CadDocument();
            TextStyle style = new TextStyle("SLDTEXTSTYLE0") { Filename = "txt.shx" };
            doc.TextStyles.Add(style);
            doc.Entities.Add(new ACadSharp.Entities.MText { Value = @"%%c6.6 {\fGDT;x} 10\P{\Fgdt.shx;v}%%c11 {\fArial|b0|i0;x}", Height = 2.5, Style = style });

            Text text = Import(doc).Single();
            Assert.AreEqual("\u00D86.6 \u21A7 10\n\u2334\u00D811 x", text.TextString, "depth and counterbore; a letter after another font is a letter");
            Assert.AreEqual("txt", text.Font);
            Assert.IsTrue(text.IsStrokeFont);
        }

        [TestMethod]
        public void a_text_whose_style_has_the_font_gdt_shows_symbols_for_its_small_letters()
        {
            ACadSharp.CadDocument doc = new ACadSharp.CadDocument();
            TextStyle style = new TextStyle("GDT") { Filename = "gdt.shx" };
            doc.TextStyles.Add(style);
            doc.Entities.Add(new ACadSharp.Entities.TextEntity { Value = "n12 A", Height = 2.5, Style = style });

            Text text = Import(doc).Single();
            Assert.AreEqual("\u230012 A", text.TextString, "capitals and digits are the same in gdt");
            Assert.AreEqual(StrokeFonts.Simplex, text.Font, "a stroke font that draws the symbols");
        }

        [TestMethod]
        public void the_symbols_of_geometric_tolerancing_are_written_in_the_font_gdt()
        {
            ACadSharp.CadDocument doc = Export(("\u2334\u230018 \u21A7 10.6", "txt"), ("\u2316\u24C2 A", "Arial"), ("\u230012", "txt"));

            ACadSharp.Entities.MText[] mtexts = doc.Entities.OfType<ACadSharp.Entities.MText>().ToArray();
            Assert.AreEqual(2, mtexts.Length, "only an MTEXT can switch the font");
            Assert.AreEqual(@"{\Fgdt;v}%%c18 {\Fgdt;x} 10.6", mtexts[0].Value, "counterbore and depth; the diameter is %%c in every font");
            Assert.AreEqual(@"{\Fgdt;jm} A", mtexts[1].Value, "one group for symbols that follow each other");
            Assert.AreEqual("%%c12", doc.Entities.OfType<ACadSharp.Entities.TextEntity>().Single().Value, "the diameter alone needs no MTEXT");

            Text[] back = Project.ReadFromFile(TestContext.TestName + ".dxf", "dxf").GetActiveModel().AllObjects.OfType<Text>().ToArray();
            CollectionAssert.AreEquivalent(new[] { "\u2334\u00D818 \u21A7 10.6", "\u2316\u24C2 A", "\u00D812" }, back.Select(t => t.TextString).ToArray(),
                "the symbols come back; %%c is read as \u00D8 as always");
            Assert.AreEqual("txt", back.Single(t => t.TextString.StartsWith("\u2334")).Font, "the font of the text stays");
        }

        private ACadSharp.CadDocument Export(params (string text, string font)[] texts)
        {
            Project project = Project.CreateSimpleProject();
            double y = 0;
            foreach ((string s, string font) in texts)
            {
                Text text = Text.Construct();
                text.Font = font;
                text.TextString = s;
                text.Location = new GeoPoint(0, y, 0);
                text.LineDirection = GeoVector.XAxis;
                text.GlyphDirection = GeoVector.YAxis;
                text.TextSize = 3.5;
                project.GetModel(0).Add(text);
                y += 10;
            }
            string file = TestContext.TestName + ".dxf";
            Assert.IsTrue(project.Export(file, "dxf"));
            using (ACadSharp.IO.DxfReader reader = new ACadSharp.IO.DxfReader(file)) return reader.Read();
        }

        [TestMethod]
        public void the_symbols_of_a_feature_control_frame_are_imported()
        {
            ACadSharp.CadDocument doc = new ACadSharp.CadDocument();
            doc.Entities.Add(new ACadSharp.Entities.Tolerance
            {
                // as SolidWorks writes it, with empty cells at the end of the lines; the line break is written as ^J
                Text = @"{\Fgdt;f}%%v0.05%%v%%vA%%v%%v%%v" + "\n" + @"{\Fgdt;j}%%v{\Fgdt;n}0.1{\Fgdt;m}%%vB%%v%%v" + "\n",
                InsertionPoint = new CSMath.XYZ(10, 20, 0),
                Direction = CSMath.XYZ.AxisX,
            });

            Text text = Import(doc).Single();
            Assert.AreEqual("\u2225|0.05||A\n\u2316|\u23000.1\u24C2|B", text.TextString, "parallelism; position, diameter and maximum material condition");
        }
    }
}
