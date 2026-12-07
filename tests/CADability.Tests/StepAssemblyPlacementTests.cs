using CADability.GeoObject;
using System.Globalization;
using System.Runtime.CompilerServices;
using Path = System.IO.Path;

namespace CADability.Tests
{
    /// <summary>
    /// Regression for issue #583: a component of an assembly is placed by a REPRESENTATION_RELATIONSHIP_WITH_TRANSFORMATION
    /// with an ITEM_DEFINED_TRANSFORMATION. Usually rep_1 is the representation of the component and rep_2 the one of the
    /// assembly, SolidWorks writes it the other way round. Both orders describe the same placement: the component's
    /// placement is moved onto the assembly's placement. With rep_1 = assembly the component was turned correctly but
    /// moved to the wrong place.
    /// </summary>
    [TestClass]
    public class StepAssemblyPlacementTests
    {
        private static string StepFile(string name, [CallerFilePath] string thisFile = "")
            => Path.Combine(Path.GetDirectoryName(thisFile), "Files", "Step", name);

        // issue101.stp: a single solid (250 x 250 x 40 mm) of the product #887 with the definition #881, whose shape
        // representation #879 contains the identity placement #523 in the context #871. The assembly gets a context of its own,
        // as in real files
        private const string PartRepresentation = "#879=SHAPE_REPRESENTATION('',(#523),#871);";

        private static string Point(GeoPoint p) => string.Format(CultureInfo.InvariantCulture, "({0:R},{1:R},{2:R})", p.x, p.y, p.z);
        private static string Direction(GeoVector v) => string.Format(CultureInfo.InvariantCulture, "({0:R},{1:R},{2:R})", v.x, v.y, v.z);

        /// <summary>
        /// Puts the part of issue101.stp into an assembly. The part's placement <paramref name="component"/> (in the part's
        /// representation) is moved onto <paramref name="assembly"/> (in the assembly's representation).
        /// </summary>
        private static string WriteAssembly(bool reversed, CoordSys component, CoordSys assembly, [CallerMemberName] string name = "")
        {
            string text = File.ReadAllText(StepFile("issue101.stp")).Replace("\r\n", "\n");
            Assert.IsTrue(text.Contains(PartRepresentation), "the fixture should contain the shape representation of the part");
            string rep1 = reversed ? "#9004" : "#879";
            string rep2 = reversed ? "#879" : "#9004";
            string item1 = reversed ? "#9006" : "#9020";
            string item2 = reversed ? "#9020" : "#9006";
            string entities =
                "#879=SHAPE_REPRESENTATION('',(#523,#9020),#871);\n" +
                "#9020=AXIS2_PLACEMENT_3D('',#9021,#9022,#9023);\n" +
                "#9021=CARTESIAN_POINT(''," + Point(component.Location) + ");\n" +
                "#9022=DIRECTION(''," + Direction(component.Normal) + ");\n" +
                "#9023=DIRECTION(''," + Direction(component.DirectionX) + ");\n" +
                "#9000=PRODUCT('Assembly','Assembly',$,(#886));\n" +
                "#9001=PRODUCT_DEFINITION_FORMATION('',$,#9000);\n" +
                "#9002=PRODUCT_DEFINITION('Assembly','Assembly',#9001,#880);\n" +
                "#9003=PRODUCT_DEFINITION_SHAPE('',$,#9002);\n" +
                "#9004=SHAPE_REPRESENTATION('',(#9005,#9006),#9030);\n" +
                "#9030=(GEOMETRIC_REPRESENTATION_CONTEXT(3) GLOBAL_UNCERTAINTY_ASSIGNED_CONTEXT((#869)) GLOBAL_UNIT_ASSIGNED_CONTEXT((#873,#875,#876)) REPRESENTATION_CONTEXT('','3D'));\n" +
                "#9005=AXIS2_PLACEMENT_3D('',#9007,#9008,#9009);\n" +
                "#9006=AXIS2_PLACEMENT_3D('',#9010,#9011,#9012);\n" +
                "#9007=CARTESIAN_POINT('',(0.,0.,0.));\n" +
                "#9008=DIRECTION('',(0.,0.,1.));\n" +
                "#9009=DIRECTION('',(1.,0.,0.));\n" +
                "#9010=CARTESIAN_POINT(''," + Point(assembly.Location) + ");\n" +
                "#9011=DIRECTION(''," + Direction(assembly.Normal) + ");\n" +
                "#9012=DIRECTION(''," + Direction(assembly.DirectionX) + ");\n" +
                "#9013=SHAPE_DEFINITION_REPRESENTATION(#9003,#9004);\n" +
                "#9014=NEXT_ASSEMBLY_USAGE_OCCURRENCE('1','','',#9002,#881,$);\n" +
                "#9015=PRODUCT_DEFINITION_SHAPE('','',#9014);\n" +
                "#9016=CONTEXT_DEPENDENT_SHAPE_REPRESENTATION(#9017,#9015);\n" +
                "#9017=(REPRESENTATION_RELATIONSHIP('',''," + rep1 + "," + rep2 + ")REPRESENTATION_RELATIONSHIP_WITH_TRANSFORMATION(#9018)SHAPE_REPRESENTATION_RELATIONSHIP());\n" +
                "#9018=ITEM_DEFINED_TRANSFORMATION('',''," + item1 + "," + item2 + ");";
            string file = Path.Combine(Path.GetTempPath(), "cadability-" + name + "-" + Guid.NewGuid().ToString("N") + ".stp");
            File.WriteAllText(file, text.Replace(PartRepresentation, entities));
            return file;
        }

        private static List<Solid> ImportSolids(string file)
        {
            Model model = Project.ReadFromFile(file, "stp").GetActiveModel();
            List<Solid> solids = new List<Solid>();
            foreach (IGeoObject go in model.AllObjects) CollectSolids(go, solids);
            return solids;
        }

        /// <summary>
        /// The structure of the imported model with the extent of each object, for the message of a failed test
        /// </summary>
        private static string Dump(string file)
        {
            Model model = Project.ReadFromFile(file, "stp").GetActiveModel();
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            foreach (IGeoObject go in model.AllObjects) Dump(go, sb, 0);
            return sb.ToString();
        }
        private static void Dump(IGeoObject go, System.Text.StringBuilder sb, int depth)
        {
            BoundingCube e = go.GetExtent(0.0);
            sb.Append("\n" + new string(' ', 2 * depth) + go.GetType().Name + " " + (go is Block named ? named.Name : "") + " " + e.Xmin + "," + e.Ymin + "," + e.Zmin + " - " + e.Xmax + "," + e.Ymax + "," + e.Zmax);
            if (go is Block block) for (int i = 0; i < block.NumChildren; i++) Dump(block.Child(i), sb, depth + 1);
        }

        private static void CollectSolids(IGeoObject go, List<Solid> solids)
        {
            if (go is Solid solid) solids.Add(solid);
            else if (go is Block block) for (int i = 0; i < block.NumChildren; i++) CollectSolids(block.Child(i), solids);
        }

        private static CoordSys Frame(GeoPoint location, GeoVector z, GeoVector x)
        {
            z.Norm();
            x.Norm();
            return new CoordSys(location, x, z ^ x);
        }

        private static CoordSys Identity => Frame(GeoPoint.Origin, GeoVector.ZAxis, GeoVector.XAxis);

        public static IEnumerable<object[]> Placements()
        {
            // the part turned so that its z axis points along x, at (500, 0, 0), as in the issue. The reference direction
            // makes the rotation a cyclic permutation of the axes, which is not its own inverse.
            foreach (bool reversed in new[] { false, true })
            {
                yield return new object[] { reversed, "identity -> turned at (500,0,0)", Identity, Frame(new GeoPoint(500, 0, 0), GeoVector.XAxis, GeoVector.YAxis) };
                // a placement in the part that is neither at the origin nor aligned with the axes. Exporters practically always
                // use the identity here, so the convention is not settled by real files: like mapped_item, the placement in
                // the component is moved onto the placement in the assembly. Open CASCADE 8.0 reads this case differently
                // (it applies gp_Trsf::SetTransformation(assembly, component)), for the identity both agree.
                yield return new object[] { reversed, "offset part -> turned at (500,20,-70)", Frame(new GeoPoint(10, 20, 30), new GeoVector(0, 1, 0), new GeoVector(0, 0, 1)),
                    Frame(new GeoPoint(500, 20, -70), new GeoVector(1, 1, 0), new GeoVector(0, 0, 1)) };
                // a pure translation and a pure rotation
                yield return new object[] { reversed, "identity -> moved", Identity, Frame(new GeoPoint(100, 200, 300), GeoVector.ZAxis, GeoVector.XAxis) };
                yield return new object[] { reversed, "identity -> turned at the origin", Identity, Frame(GeoPoint.Origin, GeoVector.XAxis, GeoVector.YAxis) };
            }
        }

        [TestMethod]
        [DynamicData(nameof(Placements), DynamicDataSourceType.Method)]
        public void component_is_moved_onto_the_assembly_placement(bool reversed, string description, CoordSys component, CoordSys assembly)
        {
            List<Solid> parts = ImportSolids(StepFile("issue101.stp"));
            Assert.AreEqual(1, parts.Count, "the part should have one solid");
            Solid expected = (Solid)parts[0].Clone();
            expected.Modify(ModOp.Fit(component.Location, new[] { component.DirectionX, component.DirectionY, component.Normal },
                assembly.Location, new[] { assembly.DirectionX, assembly.DirectionY, assembly.Normal }));
            BoundingCube expectedExtent = expected.GetExtent(0.0);

            string file = WriteAssembly(reversed, component, assembly);
            try
            {
                List<Solid> solids = ImportSolids(file);
                if (solids.Count != 1) Assert.Fail("expected one solid, the model is:" + Dump(file));
                BoundingCube extent = solids[0].GetExtent(0.0);
                string order = (reversed ? "rep_1 = assembly" : "rep_1 = component") + ", " + description + ": ";
                const double tolerance = 1e-6;
                Assert.AreEqual(expectedExtent.Xmin, extent.Xmin, tolerance, order + "Xmin");
                Assert.AreEqual(expectedExtent.Xmax, extent.Xmax, tolerance, order + "Xmax");
                Assert.AreEqual(expectedExtent.Ymin, extent.Ymin, tolerance, order + "Ymin");
                Assert.AreEqual(expectedExtent.Ymax, extent.Ymax, tolerance, order + "Ymax");
                Assert.AreEqual(expectedExtent.Zmin, extent.Zmin, tolerance, order + "Zmin");
                Assert.AreEqual(expectedExtent.Zmax, extent.Zmax, tolerance, order + "Zmax");
            }
            finally
            {
                File.Delete(file);
            }
        }
    }
}
