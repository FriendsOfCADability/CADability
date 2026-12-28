using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using CADability;
using CADability.Attribute;

namespace CADability.ImportTests
{
    /// <summary>
    /// ACadSharp up to 3.8.95 mixed up four flags of the dimension styles in DWG files of R13 and R14 (DIMTIH, DIMTOH,
    /// DIMSE1, DIMSE2): a style with horizontal text came in with its first extension line suppressed. The styles matter when a DIMENSION
    /// becomes a CADability dimension, which is what the setting "DxfDwg.ImportDimension" = 1 asks for.
    /// </summary>
    [TestClass]
    public class DwgR14DimensionStyleTest
    {
        private static DimensionStyle[] Styles(string file)
        {
            Project project = Project.ReadFromFile(Path.Combine("Files", "ACadSharp", file), "dwg");
            Assert.IsNotNull(project, file);
            Assert.IsNotNull(project.GetActiveModel()); // converts the drawing
            return Enumerable.Range(0, project.DimensionStyleList.Count).Select(i => project.DimensionStyleList[i]).ToArray();
        }

        [TestMethod]
        [DoNotParallelize] // changes a global setting
        public void dimension_styles_of_r14_match_the_same_drawing_in_2000()
        {
            const string setting = "DxfDwg.ImportDimension";
            bool existed = Settings.GlobalSettings.ContainsSetting(setting);
            int old = Settings.GlobalSettings.GetIntValue(setting, 0); // SetValue changes the setting in place
            DimensionStyle[] r14, r2000;
            Settings.GlobalSettings.SetValue(setting, 1); // "As Dimension"
            try
            {
                r14 = Styles("sample_AC1014.dwg");
                r2000 = Styles("sample_AC1015.dwg");
            }
            finally
            {
                if (existed) Settings.GlobalSettings.SetValue(setting, old);
                else Settings.GlobalSettings.RemoveSetting(setting);
            }
            int compared = 0;
            foreach (DimensionStyle style in r14)
            {
                DimensionStyle expected = r2000.FirstOrDefault(s => string.Equals(s.Name, style.Name, System.StringComparison.OrdinalIgnoreCase));
                if (expected == null) continue;
                compared++;
                Assert.AreEqual(expected.DimNoExtLine1, style.DimNoExtLine1, style.Name + ": first extension line");
                Assert.AreEqual(expected.DimNoExtLine2, style.DimNoExtLine2, style.Name + ": second extension line");
                Assert.AreEqual(expected.DimTxtInsideHor, style.DimTxtInsideHor, style.Name + ": text inside horizontal");
                Assert.AreEqual(expected.DimTxtOutsideHor, style.DimTxtOutsideHor, style.Name + ": text outside horizontal");
            }
            Assert.IsTrue(compared > 0, "no dimension style to compare");
            Assert.IsTrue(r14.Any(s => s.DimTxtInsideHor), "the drawing has a style with horizontal text");
        }
    }
}
