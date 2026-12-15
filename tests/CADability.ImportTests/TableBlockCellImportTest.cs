using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using CADability;
using CADability.GeoObject;
using ACadSharp.Entities;

namespace CADability.ImportTests
{
    /// <summary>
    /// The content of a block cell of an ACAD_TABLE is its block record. Since ACadSharp 3.8.82 the
    /// reader keeps it as the value of the cell, and the import fell back to the ToString() of the
    /// value, which drew the object name "BLOCK_RECORD:..." into the cell. The drawing is a sample of
    /// ACadSharp (external/ACadSharp/samples): neither the DXF nor the DWG writer of ACadSharp keeps
    /// the block of a cell yet, so the table cannot be built in the test.
    /// </summary>
    [TestClass]
    public class TableBlockCellImportTest
    {
        private static readonly string Sample = System.IO.Path.Combine("Files", "ACadSharp", "sample_AC1018.dwg");

        [TestMethod]
        public void import_table_block_cell_draws_no_object_name()
        {
            ACadSharp.CadDocument doc = ACadSharp.IO.DwgReader.Read(Sample);
            List<TableEntity.Cell> cells = doc.Entities.OfType<TableEntity>()
                .SelectMany(t => t.Rows).SelectMany(r => r.Cells).ToList();
            Assert.IsTrue(cells.Any(c => c.Content?.CadValue?.Value is ACadSharp.Tables.BlockRecord),
                "test setup: a cell of the sample holds its block record as the value");

            Project project = Project.ReadFromFile(Sample, "dwg");
            Assert.IsNotNull(project);
            List<string> texts = new List<string>();
            Model model = project.GetActiveModel();
            for (int i = 0; i < model.Count; i++) CollectTexts(model[i], texts);

            CollectionAssert.Contains(texts, "This is my content", "the text cells of the table are drawn");
            Assert.IsFalse(texts.Any(t => t.Contains("BLOCK_RECORD")),
                "no object name in a block cell: " + string.Join(", ", texts.Where(t => t.Contains("BLOCK_RECORD"))));
        }

        private static void CollectTexts(IGeoObject geoObject, List<string> texts)
        {
            if (geoObject is Text text) texts.Add(text.TextString);
            if (geoObject.OwnedItems != null)
                foreach (IGeoObject child in geoObject.OwnedItems) CollectTexts(child, texts);
        }
    }
}
