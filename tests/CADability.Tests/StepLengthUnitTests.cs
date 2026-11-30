using CADability.GeoObject;
using System.Runtime.CompilerServices;
using Path = System.IO.Path;

namespace CADability.Tests
{
    /// <summary>
    /// Regression for issue #573: the length unit of a STEP file given as a CONVERSION_BASED_UNIT, like the inch that
    /// SolidWorks writes as 0.0254 of a METRE, was scaled by the bare conversion factor. The factor is expressed in the
    /// unit_component of its measure, so it has to be converted from that unit to millimetres: the part came in
    /// 1000 times too small.
    /// </summary>
    [TestClass]
    public class StepLengthUnitTests
    {
        private static string StepFile(string name, [CallerFilePath] string thisFile = "")
            => Path.Combine(Path.GetDirectoryName(thisFile), "Files", "Step", name);

        // issue101.stp: a single solid of 250 x 250 x 40 mm
        private const string MillimetreUnit = "#873=(\nLENGTH_UNIT()\nNAMED_UNIT(*)\nSI_UNIT(.MILLI.,.METRE.)\n);";

        private static string WriteVariant(string source, string search, string replacement, [CallerMemberName] string name = "")
        {
            string text = File.ReadAllText(StepFile(source)).Replace("\r\n", "\n");
            Assert.IsTrue(text.Contains(search), "the fixture should contain " + search);
            string file = Path.Combine(Path.GetTempPath(), "cadability-" + name + "-" + Guid.NewGuid().ToString("N") + ".stp");
            File.WriteAllText(file, text.Replace(search, replacement));
            return file;
        }

        private static BoundingCube Extent(string file)
        {
            try
            {
                Model model = Project.ReadFromFile(file, "stp").GetActiveModel();
                Assert.IsTrue(model.AllObjects.Count > 0, "nothing was imported");
                return model.Extent;
            }
            finally
            {
                if (Path.GetDirectoryName(file) == Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar)) File.Delete(file);
            }
        }

        private static void AssertSize(BoundingCube extent, double x, double y, double z)
        {
            double tolerance = 1e-6 * Math.Max(x, Math.Max(y, z));
            Assert.AreEqual(x, extent.Xmax - extent.Xmin, tolerance, "x");
            Assert.AreEqual(y, extent.Ymax - extent.Ymin, tolerance, "y");
            Assert.AreEqual(z, extent.Zmax - extent.Zmin, tolerance, "z");
        }

        [TestMethod]
        // the inch as SolidWorks writes it: 0.0254 of a METRE
        [DataRow("#873=(CONVERSION_BASED_UNIT('INCH',#9001) LENGTH_UNIT() NAMED_UNIT(*));\n#9001=LENGTH_MEASURE_WITH_UNIT(LENGTH_MEASURE(0.0254),#9002);\n#9002=(LENGTH_UNIT() NAMED_UNIT(*) SI_UNIT($,.METRE.));", 25.4)]
        // the inch as 25.4 MILLI METRE
        [DataRow("#873=(CONVERSION_BASED_UNIT('INCH',#9001) LENGTH_UNIT() NAMED_UNIT(*));\n#9001=LENGTH_MEASURE_WITH_UNIT(LENGTH_MEASURE(25.4),#9002);\n#9002=(LENGTH_UNIT() NAMED_UNIT(*) SI_UNIT(.MILLI.,.METRE.));", 25.4)]
        // the foot as 12 inch: a conversion based unit of a conversion based unit
        [DataRow("#873=(CONVERSION_BASED_UNIT('FOOT',#9001) LENGTH_UNIT() NAMED_UNIT(*));\n#9001=LENGTH_MEASURE_WITH_UNIT(LENGTH_MEASURE(12.),#9003);\n#9003=(CONVERSION_BASED_UNIT('INCH',#9004) LENGTH_UNIT() NAMED_UNIT(*));\n#9004=LENGTH_MEASURE_WITH_UNIT(LENGTH_MEASURE(0.0254),#9002);\n#9002=(LENGTH_UNIT() NAMED_UNIT(*) SI_UNIT($,.METRE.));", 304.8)]
        // a millimetre as a conversion based unit, as many exporters write it
        [DataRow("#873=(CONVERSION_BASED_UNIT('MILLIMETRE',#9001) LENGTH_UNIT() NAMED_UNIT(*));\n#9001=LENGTH_MEASURE_WITH_UNIT(LENGTH_MEASURE(1.),#9002);\n#9002=(LENGTH_UNIT() NAMED_UNIT(*) SI_UNIT(.MILLI.,.METRE.));", 1.0)]
        // plain SI units, which were already handled
        [DataRow("#873=(LENGTH_UNIT() NAMED_UNIT(*) SI_UNIT($,.METRE.));", 1000.0)]
        [DataRow("#873=(LENGTH_UNIT() NAMED_UNIT(*) SI_UNIT(.CENTI.,.METRE.));", 10.0)]
        [DataRow(MillimetreUnit, 1.0)]
        public void part_is_scaled_to_millimetres(string unit, double millimetresPerUnit)
        {
            BoundingCube extent = Extent(WriteVariant("issue101.stp", MillimetreUnit, unit));
            AssertSize(extent, 250 * millimetresPerUnit, 250 * millimetresPerUnit, 40 * millimetresPerUnit);
        }

        /// <summary>
        /// issue66_fma_02.stp is an assembly whose length unit is a CONVERSION_BASED_UNIT 'MILLIMETRE' of 1 MILLI METRE (#34 for the
        /// part, #77 for the assembly). Another length unit must scale the whole assembly, the placement of its part included, by
        /// the size of that unit. The placement is moved away from the origin, so that its location matters.
        /// </summary>
        [TestMethod]
        // the inch as 25.4 MILLI METRE
        [DataRow("#54=LENGTH_MEASURE_WITH_UNIT(LENGTH_MEASURE(25.4),#85);", "#88=LENGTH_MEASURE_WITH_UNIT(LENGTH_MEASURE(25.4),#102);", 25.4)]
        // the inch as SolidWorks writes it: 0.0254 of a METRE
        [DataRow("#54=LENGTH_MEASURE_WITH_UNIT(LENGTH_MEASURE(0.0254),#9085);\n#9085=(LENGTH_UNIT() NAMED_UNIT(#57) SI_UNIT($,.METRE.));",
            "#88=LENGTH_MEASURE_WITH_UNIT(LENGTH_MEASURE(0.0254),#9102);\n#9102=(LENGTH_UNIT() NAMED_UNIT(#91) SI_UNIT($,.METRE.));", 25.4)]
        // plain METRE: the geometry was scaled by 1000, but not the placement
        [DataRow("#34=(LENGTH_UNIT() NAMED_UNIT(#57) SI_UNIT($,.METRE.));", "#77=(LENGTH_UNIT() NAMED_UNIT(#91) SI_UNIT($,.METRE.));", 1000.0)]
        public void assembly_placement_is_scaled_like_the_geometry(string partUnit, string assemblyUnit, double millimetresPerUnit)
        {
            const string placement = "#70=CARTESIAN_POINT('',(0.0,0.0,0.0));";
            const string movedPlacement = "#70=CARTESIAN_POINT('',(100.0,200.0,300.0));";
            BoundingCube millimetre = Extent(WriteVariant("issue66_fma_02.stp", placement, movedPlacement));

            string text = File.ReadAllText(StepFile("issue66_fma_02.stp")).Replace("\r\n", "\n");
            text = text.Replace(placement, movedPlacement);
            // replace the line that starts like the replacement (#34=, #54=, ...)
            foreach (string replacement in new[] { partUnit, assemblyUnit })
            {
                string id = replacement.Substring(0, replacement.IndexOf('='));
                int start = text.IndexOf("\n" + id + "=") + 1;
                Assert.IsTrue(start > 0, "the fixture should contain " + id);
                int end = text.IndexOf('\n', start);
                text = text.Substring(0, start) + replacement + text.Substring(end);
            }
            string file = Path.Combine(Path.GetTempPath(), "cadability-unit-assembly-" + Guid.NewGuid().ToString("N") + ".stp");
            File.WriteAllText(file, text);
            BoundingCube scaled = Extent(file);

            double f = millimetresPerUnit;
            double tolerance = 1e-6 * f * millimetre.Size;
            Assert.AreEqual(f * millimetre.Xmin, scaled.Xmin, tolerance, "Xmin");
            Assert.AreEqual(f * millimetre.Xmax, scaled.Xmax, tolerance, "Xmax");
            Assert.AreEqual(f * millimetre.Ymin, scaled.Ymin, tolerance, "Ymin");
            Assert.AreEqual(f * millimetre.Ymax, scaled.Ymax, tolerance, "Ymax");
            Assert.AreEqual(f * millimetre.Zmin, scaled.Zmin, tolerance, "Zmin");
            Assert.AreEqual(f * millimetre.Zmax, scaled.Zmax, tolerance, "Zmax");
        }
    }
}
