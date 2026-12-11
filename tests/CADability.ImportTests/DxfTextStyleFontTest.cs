using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using CADability;
using CADability.GeoObject;

namespace CADability.ImportTests
{
    /// <summary>
    /// AutoCAD keeps the family of a TrueType text style in the style's extended data (application ACAD): group 1000
    /// is the family, e.g. "Century Gothic", group 1071 flags with 0x1000000 for italic and 0x2000000 for bold. The file
    /// name of the style (group 3) is then often empty, and the import fell back to Arial.
    /// </summary>
    [TestClass]
    public class DxfTextStyleFontTest
    {
        public TestContext TestContext { get; set; }

        private const string Font = "Liberation Sans";

        [TestMethod]
        public void import_dxf_text_takes_the_font_family_from_the_style_extended_data()
        {
            Text text = ImportWithStyle(new ACadSharp.XData.ExtendedDataString(Font), new ACadSharp.XData.ExtendedDataInteger32(34));
            Assert.AreEqual(Font, text.Font);
            Assert.IsFalse(text.Bold);
            Assert.IsFalse(text.Italic);
        }

        [TestMethod]
        public void import_dxf_text_takes_bold_and_italic_from_the_style_extended_data()
        {
            Text bold = ImportWithStyle(new ACadSharp.XData.ExtendedDataString(Font), new ACadSharp.XData.ExtendedDataInteger32(0x2000000 | 34));
            Assert.IsTrue(bold.Bold);
            Assert.IsFalse(bold.Italic);

            Text italic = ImportWithStyle(new ACadSharp.XData.ExtendedDataString(Font), new ACadSharp.XData.ExtendedDataInteger32(0x1000000));
            Assert.IsFalse(italic.Bold);
            Assert.IsTrue(italic.Italic);
        }

        [TestMethod]
        public void import_dxf_text_without_extended_data_keeps_the_previous_font_rules()
        {
            // a style without file name and without extended data is Arial, as before
            Assert.AreEqual("Arial", ImportWithStyle().Font);
        }

        private Text ImportWithStyle(params ACadSharp.XData.ExtendedDataRecord[] acadRecords)
        {
            ACadSharp.CadDocument doc = new ACadSharp.CadDocument();
            ACadSharp.Tables.TextStyle style = new ACadSharp.Tables.TextStyle("TitleBlock");
            doc.TextStyles.Add(style);
            if (acadRecords.Length > 0)
                style.ExtendedData.Add(doc.AppIds["ACAD"], acadRecords);
            doc.Entities.Add(new ACadSharp.Entities.MText
            {
                Value = "Rz 25",
                Height = 2.5,
                Style = style,
                InsertPoint = new CSMath.XYZ(5, 7, 0),
            });
            string file = this.TestContext.TestName + "_" + acadRecords.Length + "_" + System.Guid.NewGuid().ToString("N") + ".dxf";
            using (ACadSharp.IO.DxfWriter writer = new ACadSharp.IO.DxfWriter(file, doc, false)) writer.Write();

            Project project = Project.ReadFromFile(file, "dxf");
            Assert.IsNotNull(project);
            return project.GetActiveModel().AllObjects.OfType<Text>().Single();
        }
    }
}
