using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using CADability;
using CADability.GeoObject;

namespace CADability.ImportTests
{
    /// <summary>
    /// Many programs write the MTEXT column width (group 41) as the width the text has in their font, which means
    /// "one line". With another font the line came out a few percent wider and its last word was wrapped onto a line
    /// of its own, on top of the text below. A text up to 15 % wider than the column now stays on one line; a text
    /// that really needs wrapping still wraps at group 41.
    /// </summary>
    [TestClass]
    public class DxfMTextWrapTest
    {
        public TestContext TestContext { get; set; }

        private const string Content = "ALLE RECHTE AUSDRUECKLICH VORBEHALTEN.";

        [TestMethod]
        public void import_dxf_mtext_slightly_wider_than_its_column_stays_on_one_line()
        {
            BoundingCube oneLine = ImportSingle(MText(Content, 0.0)).GetBoundingCube();
            double width = oneLine.Xmax - oneLine.Xmin;

            Text text = ImportSingle(MText(Content, 0.92 * width));
            BoundingCube extent = text.GetBoundingCube();
            Assert.AreEqual(oneLine.Ymax - oneLine.Ymin, extent.Ymax - extent.Ymin, 1e-6, "still one line");
            Assert.AreEqual(width, extent.Xmax - extent.Xmin, 1e-6, "the whole text on that line");
        }

        [TestMethod]
        public void import_dxf_mtext_much_wider_than_its_column_wraps_at_the_column()
        {
            BoundingCube oneLine = ImportSingle(MText(Content, 0.0)).GetBoundingCube();
            double width = oneLine.Xmax - oneLine.Xmin;

            Text text = ImportSingle(MText(Content, 0.8 * width));
            Assert.AreEqual(0.8 * width, text.ColumnWidth, 1e-3, "group 41 is the column width");
            BoundingCube extent = text.GetBoundingCube();
            Assert.IsTrue(extent.Ymax - extent.Ymin > 1.5 * (oneLine.Ymax - oneLine.Ymin), "wrapped onto a second line");
            Assert.IsTrue(extent.Xmax - extent.Xmin <= 0.8 * width + 1e-6, "no line wider than the column");
        }

        [TestMethod]
        public void import_dxf_mtext_narrower_than_its_column_keeps_the_column_width()
        {
            BoundingCube oneLine = ImportSingle(MText(Content, 0.0)).GetBoundingCube();
            double width = oneLine.Xmax - oneLine.Xmin;

            Text text = ImportSingle(MText(Content, 1.5 * width));
            Assert.AreEqual(1.5 * width, text.ColumnWidth, 1e-3);
        }

        private Text ImportSingle(string entity)
        {
            string file = this.TestContext.TestName + ".dxf";
            File.WriteAllText(file, "  0\nSECTION\n  2\nHEADER\n  9\n$ACADVER\n  1\nAC1027\n  0\nENDSEC\n"
                + "  0\nSECTION\n  2\nENTITIES\n" + entity + "  0\nENDSEC\n  0\nEOF\n");
            Project project = Project.ReadFromFile(file, "dxf");
            Assert.IsNotNull(project);
            return project.GetActiveModel().AllObjects.OfType<Text>().Single();
        }

        private static string MText(string value, double columnWidth)
        {
            string width = columnWidth > 0.0 ? " 41\n" + columnWidth.ToString("R", CultureInfo.InvariantCulture) + "\n" : "";
            return "  0\nMTEXT\n  8\n0\n 10\n10.0\n 20\n20.0\n 30\n0.0\n 40\n0.845\n" + width + " 71\n1\n  1\n" + value + "\n";
        }
    }
}
