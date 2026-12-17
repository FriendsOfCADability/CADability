using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using CADability;
using CADability.GeoObject;
using ACadSharp.Entities;

namespace CADability.ImportTests
{
    /// <summary>
    /// Cells of an ACAD_TABLE. The drawing is a sample of ACadSharp (external/ACadSharp/samples):
    /// neither the DXF nor the DWG writer of ACadSharp keeps the block of a cell yet, so the table
    /// cannot be built in the test.
    /// </summary>
    [TestClass]
    public class TableCellImportTest
    {
        private static readonly string Sample = System.IO.Path.Combine("Files", "ACadSharp", "sample_AC1018.dwg");

        /// <summary>
        /// The content of a block cell is its block record. Since ACadSharp 3.8.82 the reader keeps it
        /// as the value of the cell, and the import fell back to the ToString() of the value, which drew
        /// the object name "BLOCK_RECORD:..." into the cell.
        /// </summary>
        [TestMethod]
        public void import_table_block_cell_draws_no_object_name()
        {
            ACadSharp.CadDocument doc = ACadSharp.IO.DwgReader.Read(Sample);
            List<TableEntity.Cell> cells = doc.Entities.OfType<TableEntity>()
                .SelectMany(t => t.Rows).SelectMany(r => r.Cells).ToList();
            Assert.IsTrue(cells.Any(c => c.Content?.CadValue?.Value is ACadSharp.Tables.BlockRecord),
                "test setup: a cell of the sample holds its block record as the value");

            List<Text> texts = ImportTexts();

            Assert.IsTrue(texts.Any(t => t.TextString == "This is my content"), "the text cells of the table are drawn");
            Assert.IsFalse(texts.Any(t => t.TextString.Contains("BLOCK_RECORD")),
                "no object name in a block cell: " + string.Join(", ", texts.Select(t => t.TextString).Where(t => t.Contains("BLOCK_RECORD"))));
        }

        /// <summary>
        /// Since ACadSharp 3.8.86 a cell without a content format of its own has one with AutoCAD's
        /// defaults, a text height of 0.18. The import took that for the height of the cell text and
        /// drew it tiny instead of falling back to half the row height.
        /// </summary>
        [TestMethod]
        public void import_table_cell_without_content_format_uses_the_row_height()
        {
            ACadSharp.CadDocument doc = ACadSharp.IO.DwgReader.Read(Sample);
            TableEntity table = doc.Entities.OfType<TableEntity>()
                .First(t => t.Rows.SelectMany(r => r.Cells).Any(c => c.Content?.CadValue?.Value as string == "Table sample"));
            TableEntity.CellContent title = table.Rows[0].Cells.Select(c => c.Content).First(c => c?.CadValue?.Value as string == "Table sample");
            Assert.IsFalse(title.Format.HasData, "test setup: the title cell has no content format in the file");
            double rowHeight = table.Rows[0].Height;

            // a table is imported as a block; the sample also has a free text "Table sample"
            List<Text> titles = ImportTexts(inBlocksOnly: true).Where(t => t.TextString == "Table sample").ToList();
            Assert.IsTrue(titles.Count > 0, "the title cell is drawn");
            foreach (Text text in titles)
            {
                BoundingCube extent = text.GetBoundingCube();
                Assert.IsTrue(extent.Ymax - extent.Ymin > 0.25 * rowHeight,
                    $"the title is drawn at about half the row height {rowHeight}, not 0.18: its extent is {extent.Ymax - extent.Ymin} high");
            }
        }

        private static List<Text> ImportTexts(bool inBlocksOnly = false)
        {
            Project project = Project.ReadFromFile(Sample, "dwg");
            Assert.IsNotNull(project);
            List<Text> texts = new List<Text>();
            Model model = project.GetActiveModel();
            for (int i = 0; i < model.Count; i++)
                if (!inBlocksOnly || model[i] is Block) CollectTexts(model[i], texts);
            return texts;
        }

        private static void CollectTexts(IGeoObject geoObject, List<Text> texts)
        {
            if (geoObject is Text text) texts.Add(text);
            if (geoObject.OwnedItems != null)
                foreach (IGeoObject child in geoObject.OwnedItems) CollectTexts(child, texts);
        }
    }
}
