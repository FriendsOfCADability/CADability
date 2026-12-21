using CADability.GeoObject;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Path = System.IO.Path;

namespace CADability.Tests
{
    /// <summary>
    /// The units and the uncertainty of a STEP representation context must apply to the items of that representation only.
    /// <list type="bullet">
    /// <item>Issue #580: a context with the angle unit SI_UNIT(.RADIAN.) did not reset the angle factor that a previous context
    /// with a CONVERSION_BASED_UNIT 'DEGREE' had set, so the cones of a part read after a DEGREE part were made with π/180.</item>
    /// <item>Issue #579: with StepImport.Parallel all threads shared one context object, so a part was made with the units that
    /// another thread had last written into it.</item>
    /// </list>
    /// shapeit-DifferenceBug5-a.stp is a part with two cones in a context with RADIAN.
    /// </summary>
    [TestClass]
    public class StepUnitContextTests
    {
        private static string StepFile(string name, [CallerFilePath] string thisFile = "")
            => Path.Combine(Path.GetDirectoryName(thisFile), "Files", "Step", name);

        private const string Source = "shapeit-DifferenceBug5-a.stp";
        private const string SemiAngleRadian = "0.19739555984988097";
        private static readonly string SemiAngleDegree = (0.19739555984988097 * 180 / Math.PI).ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        private const string DegreeConversion = "PLANE_ANGLE_MEASURE_WITH_UNIT(PLANE_ANGLE_MEASURE(0.0174532925199433),";

        private static string ReadSource() => File.ReadAllText(StepFile(Source)).Replace("\r\n", "\n");

        private static (string header, string data, string footer) Split(string text)
        {
            int data = text.IndexOf("DATA;\n") + "DATA;\n".Length;
            int end = text.LastIndexOf("ENDSEC;");
            return (text.Substring(0, data), text.Substring(data, end - data), text.Substring(end));
        }

        private static string Write(string text, [CallerMemberName] string name = "")
        {
            string file = Path.Combine(Path.GetTempPath(), "cadability-" + name + "-" + Guid.NewGuid().ToString("N") + ".stp");
            File.WriteAllText(file, text);
            return file;
        }

        private static List<Solid> Import(string file, bool parallel)
        {
            // SetValue changes the BooleanProperty of the setting in place, so it is the value that has to be kept, not the object
            bool old = Settings.GlobalSettings.GetBoolValue("StepImport.Parallel", true);
            Settings.GlobalSettings.SetValue("StepImport.Parallel", parallel);
            try
            {
                Model model = Project.ReadFromFile(file, "stp").GetActiveModel();
                List<Solid> solids = new List<Solid>();
                foreach (IGeoObject go in model.AllObjects) CollectSolids(go, solids);
                return solids;
            }
            finally
            {
                Settings.GlobalSettings.SetValue("StepImport.Parallel", old);
            }
        }

        private static void CollectSolids(IGeoObject go, List<Solid> solids)
        {
            if (go is Solid solid) solids.Add(solid);
            else if (go is Block block) for (int i = 0; i < block.NumChildren; i++) CollectSolids(block.Child(i), solids);
        }

        private static double ReferenceVolume()
        {
            List<Solid> solids = Import(StepFile(Source), false);
            Assert.AreEqual(1, solids.Count);
            double volume = solids[0].Volume(0.0);
            Assert.IsTrue(volume > 0);
            return volume;
        }

        /// <summary>
        /// Issue #580: a product in front of the part whose shape representation (one axis placement) is in a context with the angle
        /// unit DEGREE. The part itself is in its context with RADIAN.
        /// </summary>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        [DoNotParallelize] // changes a global setting
        public void radian_context_after_degree_context_resets_the_angle_unit(bool parallel)
        {
            double reference = ReferenceVolume();
            (string header, string data, string footer) = Split(ReadSource());
            string degreePart =
                "#9001=( GEOMETRIC_REPRESENTATION_CONTEXT(3) GLOBAL_UNCERTAINTY_ASSIGNED_CONTEXT((#9002)) GLOBAL_UNIT_ASSIGNED_CONTEXT((#9007,#9003,#9008)) REPRESENTATION_CONTEXT('NONE','WORKSPACE') );\n" +
                "#9002=UNCERTAINTY_MEASURE_WITH_UNIT(LENGTH_MEASURE(0.05),#9007,'','');\n" +
                "#9003=( CONVERSION_BASED_UNIT('DEGREE',#9004) NAMED_UNIT(#9009) PLANE_ANGLE_UNIT() );\n" +
                "#9004=" + DegreeConversion + "#9005);\n" +
                "#9005=( NAMED_UNIT(#9009) PLANE_ANGLE_UNIT() SI_UNIT($,.RADIAN.) );\n" +
                "#9007=( LENGTH_UNIT() NAMED_UNIT(*) SI_UNIT(.MILLI.,.METRE.) );\n" +
                "#9008=( NAMED_UNIT(#9009) SI_UNIT($,.STERADIAN.) SOLID_ANGLE_UNIT() );\n" +
                "#9009=DIMENSIONAL_EXPONENTS(0.,0.,0.,0.,0.,0.,0.);\n" +
                "#9020=CARTESIAN_POINT('',(0.,0.,0.));\n" +
                "#9021=DIRECTION('',(0.,0.,1.));\n" +
                "#9022=DIRECTION('',(1.,0.,0.));\n" +
                "#9023=AXIS2_PLACEMENT_3D('',#9020,#9021,#9022);\n" +
                "#9024=SHAPE_REPRESENTATION('degree',(#9023),#9001);\n" +
                "#9030=PRODUCT('degree','degree','',(#2));\n" +
                "#9031=PRODUCT_DEFINITION_FORMATION_WITH_SPECIFIED_SOURCE(' ','NONE',#9030,.NOT_KNOWN.);\n" +
                "#9032=PRODUCT_DEFINITION('NONE','NONE',#9031,#3);\n" +
                "#9033=PRODUCT_DEFINITION_SHAPE('NONE','NONE',#9032);\n" +
                "#9034=SHAPE_DEFINITION_REPRESENTATION(#9033,#9024);\n";
            string file = Write(header + degreePart + data + footer);
            try
            {
                List<Solid> solids = Import(file, parallel);
                Assert.AreEqual(1, solids.Count, "number of solids");
                Assert.AreEqual(reference, solids[0].Volume(0.0), 1e-6 * reference, "volume of the part with RADIAN");
            }
            finally
            {
                File.Delete(file);
            }
        }

        /// <summary>
        /// Issue #579: the part twice, as two products: first unchanged, then a copy whose context uses the angle unit DEGREE and whose
        /// cone angles are written in degrees. Both are the same solid, whichever thread makes which part.
        /// </summary>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        [DoNotParallelize] // changes a global setting
        public void parts_with_different_angle_units_get_their_own_units(bool parallel)
        {
            double reference = ReferenceVolume();
            string text = ReadSource();
            (string header, string data, string footer) = Split(text);
            // the copy: every entity number + 10000, except the application and product contexts #1 .. #3
            string copy = Regex.Replace(data, @"#(\d+)", m =>
            {
                int n = int.Parse(m.Groups[1].Value);
                return n <= 3 ? m.Value : "#" + (n + 10000);
            });
            const string radian = "#10007 =  ( NAMED_UNIT( #10010 )PLANE_ANGLE_UNIT(  )SI_UNIT( $, .RADIAN. ) );";
            StringAssert.Contains(copy, radian);
            copy = copy.Replace(radian,
                "#10007=( CONVERSION_BASED_UNIT('DEGREE',#19001) NAMED_UNIT(#10010) PLANE_ANGLE_UNIT() );\n" +
                "#19001=" + DegreeConversion + "#19002);\n" +
                "#19002=( NAMED_UNIT(#10010) PLANE_ANGLE_UNIT() SI_UNIT($,.RADIAN.) );");
            Assert.AreEqual(2, Regex.Matches(copy, Regex.Escape(SemiAngleRadian)).Count, "the part has two cones");
            copy = copy.Replace(SemiAngleRadian, SemiAngleDegree);
            string file = Write(header + data + copy + footer);
            try
            {
                for (int run = 0; run < (parallel ? 10 : 1); run++)
                {
                    List<Solid> solids = Import(file, parallel);
                    Assert.AreEqual(2, solids.Count, "number of solids");
                    for (int i = 0; i < solids.Count; i++)
                    {
                        Assert.AreEqual(reference, solids[i].Volume(0.0), 1e-6 * reference, "volume of solid " + i + ", run " + run);
                    }
                }
            }
            finally
            {
                File.Delete(file);
            }
        }
    }
}
