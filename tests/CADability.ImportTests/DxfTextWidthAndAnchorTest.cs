using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using CADability;
using CADability.GeoObject;
using CSMath;

namespace CADability.ImportTests
{
    /// <summary>
    /// A title block from SolidWorks came out of the DXF import too wide and too low: every MTEXT has a text style with a
    /// width factor (0.6 to 0.75), which the import replaced with 1, and is attached at the top, where AutoCAD puts the
    /// top of the capital letters and CADability put the top of the em box, a fifth of the letter height higher. The
    /// font is Liberation Sans, which the tests register (see <see cref="TestFonts"/>).
    /// </summary>
    [TestClass]
    public class DxfTextWidthAndAnchorTest
    {
        public TestContext TestContext { get; set; }

        private const string Font = "Liberation Sans";

        [TestMethod]
        public void import_mtext_takes_the_width_factor_of_its_text_style()
        {
            Text text = ImportSingle(new ACadSharp.Entities.MText { Value = "HHHH", Height = 10.0, InsertPoint = new XYZ(5, 7, 0) }, 0.7);
            Assert.AreEqual(0.7, text.LineDirection.Length / text.GlyphDirection.Length, 1e-9, "width factor of the style");
        }

        [TestMethod]
        public void import_mtext_width_code_at_the_start_overrides_the_text_style()
        {
            Text absolute = ImportSingle(new ACadSharp.Entities.MText { Value = "\\W0.5;HHHH", Height = 10.0 }, 0.8);
            Assert.AreEqual(0.5, absolute.LineDirection.Length / absolute.GlyphDirection.Length, 1e-9, "\\W0.5;");
            Assert.AreEqual("HHHH", absolute.TextString);

            Text relative = ImportSingle(new ACadSharp.Entities.MText { Value = "{\\W0.5x;HHHH}", Height = 10.0 }, 0.8);
            Assert.AreEqual(0.4, relative.LineDirection.Length / relative.GlyphDirection.Length, 1e-9, "\\W0.5x; of a style with 0.8");

            Text later = ImportSingle(new ACadSharp.Entities.MText { Value = "HH\\W0.5;HH", Height = 10.0 }, 0.8);
            Assert.AreEqual(0.8, later.LineDirection.Length / later.GlyphDirection.Length, 1e-9, "a width code after the first character changes only part of the text and is ignored");
        }

        [TestMethod]
        public void import_mtext_attached_at_the_top_has_the_top_of_its_capital_letters_at_the_insertion_point()
        {
            Text text = ImportSingle(new ACadSharp.Entities.MText
            {
                Value = "HHHH",
                Height = 10.0,
                InsertPoint = new XYZ(5, 7, 0),
                AttachmentPoint = ACadSharp.Entities.AttachmentPointType.TopLeft,
            }, 1.0);
            var ext = text.GetOutline().GetExtent();
            Assert.AreEqual(7.0, ext.Ymax, 1e-6, "top of the H");
            Assert.AreEqual(-3.0, ext.Ymin, 1e-6, "baseline: one text height below");
            Assert.IsTrue(ext.Xmin > 5.0 && ext.Xmin < 7.0, "the H starts right of the insertion point, by its side bearing");
        }

        [TestMethod]
        public void import_mtext_attached_in_the_middle_has_the_middle_of_its_capital_letters_at_the_insertion_point()
        {
            Text text = ImportSingle(new ACadSharp.Entities.MText
            {
                Value = "HHHH",
                Height = 10.0,
                InsertPoint = new XYZ(5, 7, 0),
                AttachmentPoint = ACadSharp.Entities.AttachmentPointType.MiddleCenter,
            }, 1.0);
            var ext = text.GetOutline().GetExtent();
            Assert.AreEqual(12.0, ext.Ymax, 1e-6, "top of the H");
            Assert.AreEqual(2.0, ext.Ymin, 1e-6, "baseline");
        }

        [TestMethod]
        public void import_text_aligned_at_the_top_has_the_top_of_its_capital_letters_at_the_alignment_point()
        {
            Text text = ImportSingle(new ACadSharp.Entities.TextEntity
            {
                Value = "HHHH",
                Height = 10.0,
                InsertPoint = new XYZ(5, 7, 0),
                AlignmentPoint = new XYZ(5, 7, 0),
                VerticalAlignment = ACadSharp.Entities.TextVerticalAlignmentType.Top,
            }, 1.0);
            var ext = text.GetOutline().GetExtent();
            Assert.AreEqual(7.0, ext.Ymax, 1e-6, "top of the H");
            Assert.AreEqual(-3.0, ext.Ymin, 1e-6, "baseline");
        }

        [TestMethod]
        public void export_round_trip_keeps_texts_aligned_at_the_top_and_in_the_middle_in_place()
        {
            foreach (Text.AlignMode mode in new[] { Text.AlignMode.Top, Text.AlignMode.Center })
            {
                foreach (string value in new[] { "only 6 days left", "first line\nsecond line" })
                {
                    Text text = Text.Construct();
                    text.Font = Font;
                    text.TextString = value;
                    text.Location = new GeoPoint(5, 7, 0);
                    text.LineDirection = GeoVector.XAxis;
                    text.GlyphDirection = GeoVector.YAxis;
                    text.TextSize = 12.0;
                    text.LineDirection = 0.7 * text.LineDirection; // narrow, as in the title block
                    text.Alignment = mode;
                    // without an explicit spacing, MTEXT brings AutoCAD's spacing of 5/3 of the text height back
                    if (value.Contains("\n")) text.LineSpacing = 1.4;
                    var extent = text.GetOutline().GetExtent();

                    Text back = RoundTrip(text);
                    string what = mode + ", " + value.Replace("\n", "\\n") + ": ";
                    Assert.AreEqual(mode, back.Alignment, what + "alignment");
                    Assert.AreEqual(0.7, back.LineDirection.Length / back.GlyphDirection.Length, 1e-9, what + "width factor");
                    var backExtent = back.GetOutline().GetExtent();
                    Assert.AreEqual(extent.Xmin, backExtent.Xmin, 1e-6, what + "Xmin");
                    Assert.AreEqual(extent.Xmax, backExtent.Xmax, 1e-6, what + "Xmax");
                    Assert.AreEqual(extent.Ymin, backExtent.Ymin, 1e-6, what + "Ymin");
                    Assert.AreEqual(extent.Ymax, backExtent.Ymax, 1e-6, what + "Ymax");
                }
            }
        }

        // --- helpers -------------------------------------------------------------------------

        /// <summary>
        /// Writes <paramref name="entity"/> with a text style of the test font and the width factor
        /// <paramref name="styleWidth"/> into a DXF file and imports it again.
        /// </summary>
        private Text ImportSingle(ACadSharp.Entities.Entity entity, double styleWidth)
        {
            ACadSharp.CadDocument doc = new ACadSharp.CadDocument();
            // named like the font: the import takes the name of a TrueType style as the font, and an unknown name would
            // be the default font, which is another one on Windows than on Linux
            ACadSharp.Tables.TextStyle style = new ACadSharp.Tables.TextStyle(Font) { Filename = Font + ".ttf", Width = styleWidth };
            doc.TextStyles.Add(style);
            if (entity is ACadSharp.Entities.MText mText) mText.Style = style;
            if (entity is ACadSharp.Entities.TextEntity textEntity) textEntity.Style = style;
            doc.Entities.Add(entity);
            string file = this.TestContext.TestName + ".dxf";
            using (ACadSharp.IO.DxfWriter writer = new ACadSharp.IO.DxfWriter(file, doc, false)) writer.Write();
            return ReadSingle(file);
        }

        private Text RoundTrip(Text text)
        {
            Project project = Project.CreateSimpleProject();
            project.GetModel(0).Add(text.Clone());
            string file = this.TestContext.TestName + ".dxf";
            Assert.IsTrue(project.Export(file, "dxf"), "export must succeed");
            return ReadSingle(file);
        }

        private static Text ReadSingle(string file)
        {
            Project project = Project.ReadFromFile(file, "dxf");
            Assert.IsNotNull(project);
            Text text = project.GetActiveModel().AllObjects.OfType<Text>().Single();
            Assert.AreEqual(Font, text.Font, "the import measured the text with the test font");
            return text;
        }
    }
}
