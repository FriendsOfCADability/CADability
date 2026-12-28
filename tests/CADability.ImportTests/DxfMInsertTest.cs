using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using CADability;
using CADability.GeoObject;
using CSMath;
using AcadInsert = ACadSharp.Entities.Insert;

namespace CADability.ImportTests
{
    /// <summary>
    /// An INSERT with several rows and columns (MINSERT) places its block once for each cell of the grid. The import
    /// placed only the first one.
    /// </summary>
    [TestClass]
    public class DxfMInsertTest
    {
        public TestContext TestContext { get; set; }

        private static ACadSharp.CadDocument Document(out ACadSharp.Tables.BlockRecord record)
        {
            ACadSharp.CadDocument doc = new ACadSharp.CadDocument();
            record = new ACadSharp.Tables.BlockRecord("block1");
            record.Entities.Add(new ACadSharp.Entities.Line(new XYZ(0, 0, 0), new XYZ(2, 1, 0)));
            doc.BlockRecords.Add(record);
            return doc;
        }

        private Project Import(ACadSharp.CadDocument doc, string format = "dxf")
        {
            string file = this.TestContext.TestName + "." + format;
            if (format == "dwg")
            {
                using (ACadSharp.IO.DwgWriter writer = new ACadSharp.IO.DwgWriter(file, doc)) writer.Write();
            }
            else
            {
                using (ACadSharp.IO.DxfWriter writer = new ACadSharp.IO.DxfWriter(file, doc, false)) writer.Write();
            }
            Project project = Project.ReadFromFile(file, format);
            Assert.IsNotNull(project);
            return project;
        }

        private static IEnumerable<Line> Lines(IGeoObject go)
        {
            if (go is Line line) return new[] { line };
            return go is Block block ? block.Children.SelectMany(Lines) : Enumerable.Empty<Line>();
        }

        private static Line[] Lines(Project project) => project.GetActiveModel().AllObjects.SelectMany(Lines).ToArray();

        private static void AssertLine(Line[] lines, GeoPoint start, GeoPoint end)
        {
            Assert.AreEqual(1, lines.Count(l => (l.StartPoint | start) < 1e-6 && (l.EndPoint | end) < 1e-6),
                "line from " + start + " to " + end);
        }

        [TestMethod]
        [DataRow("dxf")]
        [DataRow("dwg")]
        public void all_rows_and_columns_are_imported(string format)
        {
            ACadSharp.CadDocument doc = Document(out ACadSharp.Tables.BlockRecord record);
            doc.Entities.Add(new AcadInsert(record)
            {
                InsertPoint = new XYZ(100, 50, 0), RowCount = 2, ColumnCount = 3, RowSpacing = 20, ColumnSpacing = 10
            });

            Project project = Import(doc, format);
            Assert.AreEqual(1, project.GetActiveModel().Count, "the grid is one object, as in the drawing");
            Line[] lines = Lines(project);
            Assert.AreEqual(6, lines.Length);
            for (int row = 0; row < 2; row++)
            {
                for (int column = 0; column < 3; column++)
                {
                    double x = 100 + 10 * column, y = 50 + 20 * row;
                    AssertLine(lines, new GeoPoint(x, y, 0), new GeoPoint(x + 2, y + 1, 0));
                }
            }
        }

        [TestMethod]
        public void the_grid_is_rotated_but_its_spacing_is_not_scaled()
        {
            ACadSharp.CadDocument doc = Document(out ACadSharp.Tables.BlockRecord record);
            record.BlockEntity.BasePoint = new XYZ(1, 1, 0);
            doc.Entities.Add(new AcadInsert(record)
            {
                InsertPoint = new XYZ(100, 0, 0), Rotation = Math.PI / 2, XScale = 3, YScale = 2,
                RowCount = 2, ColumnCount = 2, RowSpacing = 20, ColumnSpacing = -10
            });

            Line[] lines = Lines(Import(doc));
            Assert.AreEqual(4, lines.Length);
            // relative to the base point and scaled, the line runs from (-3, -2) to (3, 0); a quarter turn makes (x, y) (-y, x)
            foreach (double column in new[] { 0.0, -10.0 })
            {
                foreach (double row in new[] { 0.0, 20.0 })
                {
                    AssertLine(lines, new GeoPoint(100 + 2 - row, -3 + column, 0), new GeoPoint(100 - row, 3 + column, 0));
                }
            }
        }

        [TestMethod]
        public void contents_on_layer_zero_take_layer_and_color_of_the_insert()
        {
            ACadSharp.CadDocument doc = Document(out ACadSharp.Tables.BlockRecord record);
            record.Entities.Add(new ACadSharp.Entities.Line(new XYZ(0, 0, 0), new XYZ(0, 5, 0)) { Color = ACadSharp.Color.ByBlock });
            ACadSharp.Tables.Layer layer = new ACadSharp.Tables.Layer("parts") { Color = new ACadSharp.Color(255, 0, 0) };
            doc.Layers.Add(layer);
            // the same INSERT without and with a grid must look the same
            doc.Entities.Add(new AcadInsert(record) { Layer = layer, Color = new ACadSharp.Color(0, 0, 255) });
            doc.Entities.Add(new AcadInsert(record) { Layer = layer, Color = new ACadSharp.Color(0, 0, 255), ColumnCount = 2, ColumnSpacing = 10 });

            Project project = Import(doc);
            string[] Look(IGeoObject go) => Lines(go).Select(l => l.Layer?.Name + "/" + l.ColorDef.Color.ToArgb().ToString("X")).ToArray();
            IGeoObject[] objects = project.GetActiveModel().AllObjects.OfType<IGeoObject>().ToArray();
            Assert.AreEqual(2, objects.Length);
            string[] single = Look(objects[0]);
            Assert.AreEqual(2, single.Length);
            StringAssert.StartsWith(single[0], "parts/");
            CollectionAssert.AreEqual(single.Concat(single).ToArray(), Look(objects[1]));
            Assert.AreEqual("parts", objects[1].Layer.Name);
        }

        [TestMethod]
        public void a_grid_inside_a_block_is_imported_completely()
        {
            ACadSharp.CadDocument doc = Document(out ACadSharp.Tables.BlockRecord record);
            ACadSharp.Tables.BlockRecord outer = new ACadSharp.Tables.BlockRecord("outer");
            outer.Entities.Add(new AcadInsert(record) { ColumnCount = 3, ColumnSpacing = 10 });
            doc.BlockRecords.Add(outer);
            doc.Entities.Add(new AcadInsert(outer) { InsertPoint = new XYZ(0, 100, 0), RowCount = 2, RowSpacing = 50 });

            Line[] lines = Lines(Import(doc));
            Assert.AreEqual(6, lines.Length);
            AssertLine(lines, new GeoPoint(20, 150, 0), new GeoPoint(22, 151, 0));
        }

        [TestMethod]
        public void rows_and_columns_without_spacing_are_not_stacked()
        {
            ACadSharp.CadDocument doc = Document(out ACadSharp.Tables.BlockRecord record);
            doc.Entities.Add(new AcadInsert(record) { RowCount = 4, ColumnCount = 2, ColumnSpacing = 10 });
            Assert.AreEqual(2, Lines(Import(doc)).Length);
        }

        [TestMethod]
        public void a_grid_beyond_the_limit_stops_the_import()
        {
            ACadSharp.CadDocument doc = Document(out ACadSharp.Tables.BlockRecord record);
            doc.Entities.Add(new AcadInsert(record) { RowCount = 30000, ColumnCount = 30000, RowSpacing = 1, ColumnSpacing = 1 });
            Exception ex = null;
            try { Import(doc); }
            catch (Exception e) { ex = e; }
            Assert.IsNotNull(ex, "9 * 10^8 copies must be refused");
            StringAssert.Contains(ex.Message, "DxfDwg.MaxImportObjects");
        }
    }
}
