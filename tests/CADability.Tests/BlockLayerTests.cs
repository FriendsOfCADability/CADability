using System.Reflection;
using ACadSharp;
using ACadSharp.IO;
using ACadSharp.Tables;
using CADability.Attribute;
using CADability.GeoObject;
using AcadColor = ACadSharp.Color;
using AcadLine = ACadSharp.Entities.Line;
using AcadInsert = ACadSharp.Entities.Insert;
using AcadLayer = ACadSharp.Tables.Layer;
using Block = CADability.GeoObject.Block;
using Hatch = CADability.GeoObject.Hatch;
using Layer = CADability.Attribute.Layer;
using Line = CADability.GeoObject.Line;
using Path = CADability.GeoObject.Path;

namespace CADability.Tests
{
    /// <summary>
    /// The "floating" layer 0 of blocks: in AutoCAD the contents of a block that are on layer "0"
    /// are drawn on the layer of the INSERT. The DXF import used to move them to that layer for
    /// good (#293), so they stayed behind when the block was moved to another layer later, and
    /// the export wrote them on that layer instead of layer "0". They have
    /// <see cref="Layer.FromParent"/> now, the counterpart of <see cref="ColorDef.CDfromParent"/>.
    /// </summary>
    [TestClass]
    public class BlockLayerTests
    {
        public TestContext TestContext { get; set; }

        // y coordinates that identify the lines of the test block
        private const double LayerZeroY = 0, OwnLayerY = 20;

        /// <summary>
        /// A block with a line on layer "0" and a line on layer "green", placed on layer "rebars".
        /// </summary>
        private static CadDocument SingleBlockDocument()
        {
            CadDocument doc = new CadDocument();
            AcadLayer rebars = new AcadLayer("rebars") { Color = new AcadColor(1) };
            AcadLayer walls = new AcadLayer("walls") { Color = new AcadColor(4) };
            AcadLayer green = new AcadLayer("green") { Color = new AcadColor(3) };
            doc.Layers.Add(rebars);
            doc.Layers.Add(walls);
            doc.Layers.Add(green);
            BlockRecord block = new BlockRecord("rebar");
            block.Entities.Add(MakeLine(LayerZeroY, doc.Layers["0"]));
            block.Entities.Add(MakeLine(OwnLayerY, green));
            doc.BlockRecords.Add(block);
            doc.Entities.Add(new AcadInsert(block) { Layer = rebars });
            return doc;
        }

        [TestMethod]
        public void DxfBlockContentsOnLayerZeroAreShownAndHiddenWithTheLayerOfTheInsert()
        {
            Project project = ImportProject(SingleBlockDocument());
            Model model = project.GetActiveModel();
            Layer rebars = project.LayerList.Find("rebars"), walls = project.LayerList.Find("walls"), green = project.LayerList.Find("green");
            Block placed = model.AllObjects.OfType<Block>().Single();
            Line floating = LineAt(placed, LayerZeroY), fixedLine = LineAt(placed, OwnLayerY);

            Assert.AreSame(rebars, placed.Layer);
            Assert.IsTrue(floating.IsLayerFromParent, "layer 0 inside the block: the layer of the parent");
            Assert.AreSame(rebars, floating.Layer, "shown on the layer of the INSERT");
            Assert.IsFalse(fixedLine.IsLayerFromParent);
            Assert.AreSame(green, fixedLine.Layer);

            // the display lists of a view are kept per layer
            Dictionary<Layer, List<IGeoObject>> lists = DisplayListsByLayer(placed);
            CollectionAssert.Contains(lists[rebars], floating);
            CollectionAssert.Contains(lists[green], fixedLine);
            Assert.IsFalse(lists.ContainsKey(walls));

            // picking with the visible layers of a view: hidden with the layer of the INSERT
            BoundingRect atFloating = new BoundingRect(4, LayerZeroY - 1, 6, LayerZeroY + 1);
            Assert.AreEqual(1, Pick(model, atFloating, rebars).Count, "visible with the layer of the INSERT");
            Assert.AreEqual(0, Pick(model, atFloating, walls, green).Count, "hidden with the layer of the INSERT");
        }

        [TestMethod]
        public void MovingTheBlockToAnotherLayerMovesItsContentsFromParent()
        {
            Project project = ImportProject(SingleBlockDocument());
            Model model = project.GetActiveModel();
            Layer rebars = project.LayerList.Find("rebars"), walls = project.LayerList.Find("walls"), green = project.LayerList.Find("green");
            Block placed = model.AllObjects.OfType<Block>().Single();
            Line floating = LineAt(placed, LayerZeroY), fixedLine = LineAt(placed, OwnLayerY);

            placed.Layer = walls;

            Assert.IsTrue(floating.IsLayerFromParent);
            Assert.AreSame(walls, floating.Layer, "the contents on layer 0 move with the block");
            Assert.AreSame(green, fixedLine.Layer, "contents with a layer of their own stay");
            Dictionary<Layer, List<IGeoObject>> lists = DisplayListsByLayer(placed);
            CollectionAssert.Contains(lists[walls], floating);
            Assert.IsFalse(lists.ContainsKey(rebars));
            BoundingRect atFloating = new BoundingRect(4, LayerZeroY - 1, 6, LayerZeroY + 1);
            Assert.AreEqual(1, Pick(model, atFloating, walls).Count);
            Assert.AreEqual(0, Pick(model, atFloating, rebars, green).Count);

            // undo brings the block back, and the contents with it
            Assert.IsTrue(project.Undo.UndoLastStep());
            Assert.AreSame(rebars, placed.Layer);
            Assert.AreSame(rebars, floating.Layer);
        }

        [TestMethod]
        public void DxfNestedBlockContentsOnLayerZeroFollowTheOutermostInsert()
        {
            CadDocument doc = new CadDocument();
            AcadLayer layerZero = doc.Layers["0"];
            AcadLayer rebars = new AcadLayer("rebars") { Color = new AcadColor(1) };
            AcadLayer walls = new AcadLayer("walls") { Color = new AcadColor(4) };
            AcadLayer green = new AcadLayer("green") { Color = new AcadColor(3) };
            doc.Layers.Add(rebars);
            doc.Layers.Add(walls);
            doc.Layers.Add(green);
            BlockRecord inner = new BlockRecord("inner");
            inner.Entities.Add(MakeLine(LayerZeroY, layerZero));
            doc.BlockRecords.Add(inner);
            BlockRecord outer = new BlockRecord("outer");
            // nested on layer 0: everything comes from the outer INSERT
            outer.Entities.Add(new AcadInsert(inner) { Layer = layerZero });
            // nested on its own layer: that wins over the outer INSERT
            outer.Entities.Add(new AcadInsert(inner) { Layer = green, InsertPoint = new CSMath.XYZ(100, 0, 0) });
            doc.BlockRecords.Add(outer);
            doc.Entities.Add(new AcadInsert(outer) { Layer = rebars });

            Project project = ImportProject(doc);
            Layer wallsLayer = project.LayerList.Find("walls");
            Block placed = project.GetActiveModel().AllObjects.OfType<Block>().Single();
            Block nestedFloating = (Block)placed.Item(0), nestedGreen = (Block)placed.Item(1);

            Assert.IsTrue(nestedFloating.IsLayerFromParent);
            Assert.AreEqual("rebars", nestedFloating.Layer.Name);
            Assert.IsTrue(LineAt(nestedFloating, LayerZeroY).IsLayerFromParent);
            Assert.AreEqual("rebars", LineAt(nestedFloating, LayerZeroY).Layer.Name, "resolved against the outermost INSERT");
            Assert.IsFalse(nestedGreen.IsLayerFromParent);
            Assert.AreEqual("green", nestedGreen.Layer.Name);
            Assert.IsTrue(LineAt(nestedGreen, LayerZeroY).IsLayerFromParent);
            Assert.AreEqual("green", LineAt(nestedGreen, LayerZeroY).Layer.Name, "layer 0 inside the nested block: layer of the nested INSERT");

            placed.Layer = wallsLayer;

            Assert.AreSame(wallsLayer, nestedFloating.Layer);
            Assert.AreSame(wallsLayer, LineAt(nestedFloating, LayerZeroY).Layer, "the outermost INSERT moves the nested contents");
            Assert.AreEqual("green", LineAt(nestedGreen, LayerZeroY).Layer.Name);
            Dictionary<Layer, List<IGeoObject>> lists = DisplayListsByLayer(placed);
            CollectionAssert.Contains(lists[wallsLayer], LineAt(nestedFloating, LayerZeroY));
            Assert.IsFalse(lists.Keys.Any(l => l.Name == "rebars"));
        }

        [TestMethod]
        public void DxfInsertOnLayerZeroInModelSpaceKeepsItsContentsThere()
        {
            CadDocument doc = SingleBlockDocument();
            doc.Entities.OfType<AcadInsert>().Single().Layer = doc.Layers["0"];

            Project project = ImportProject(doc);
            Block placed = project.GetActiveModel().AllObjects.OfType<Block>().Single();

            Assert.IsFalse(placed.IsLayerFromParent, "layer 0 only floats inside a block definition");
            Assert.AreEqual("0", placed.Layer.Name);
            Assert.IsTrue(LineAt(placed, LayerZeroY).IsLayerFromParent);
            Assert.AreEqual("0", LineAt(placed, LayerZeroY).Layer.Name);
        }

        [TestMethod]
        [DataRow("dxf")]
        [DataRow("dwg")]
        public void ExportWritesBlockContentsFromParentOnLayerZeroAndTheRoundTripKeepsThem(string format)
        {
            Project project = ImportProject(SingleBlockDocument(), "_" + format + "_in");
            Block placed = project.GetActiveModel().AllObjects.OfType<Block>().Single();
            // moved after the import: the file must not show where the block was before
            placed.Layer = project.LayerList.Find("walls");

            string file = TestContext.TestName + "_" + format + "_out." + format;
            Assert.IsTrue(project.Export(file, format));

            CadDocument written;
            if (format == "dwg") using (DwgReader reader = new DwgReader(file)) written = reader.Read();
            else using (DxfReader reader = new DxfReader(file))
            {
                // otherwise the reader empties ACadSharp's cache of DXF maps when it is disposed, and a DXF import or
                // export of a test running at the same time fails or loses an entity (see DxfParallelImportTests)
                reader.Configuration.ClearCache = false;
                written = reader.Read();
            }
            AcadInsert insert = written.Entities.OfType<AcadInsert>().Single();
            Assert.AreEqual("walls", insert.Layer.Name);
            List<AcadLine> lines = insert.Block.Entities.OfType<AcadLine>().ToList();
            Assert.AreEqual(2, lines.Count);
            Assert.AreEqual("0", lines.Single(l => Math.Abs(l.StartPoint.Y - LayerZeroY) < 1e-6).Layer.Name, "the layer of the parent is layer 0 of the block definition");
            Assert.AreEqual("green", lines.Single(l => Math.Abs(l.StartPoint.Y - OwnLayerY) < 1e-6).Layer.Name);

            Project again = Project.ReadFromFile(file, format);
            Block placedAgain = again.GetActiveModel().AllObjects.OfType<Block>().Single();
            Line floating = LineAt(placedAgain, LayerZeroY);
            Assert.AreEqual("walls", placedAgain.Layer.Name);
            Assert.IsTrue(floating.IsLayerFromParent, "still the layer of the parent after the round trip");
            Assert.AreEqual("walls", floating.Layer.Name);
            Assert.IsFalse(LineAt(placedAgain, OwnLayerY).IsLayerFromParent);
            Assert.AreEqual("green", LineAt(placedAgain, OwnLayerY).Layer.Name);
            placedAgain.Layer = again.LayerList.Find("green");
            Assert.AreEqual("green", floating.Layer.Name);
        }

        [TestMethod]
        public void JsonKeepsTheLayerFromParent()
        {
            Project imported = ImportProject(SingleBlockDocument());
            MemoryStream written = new MemoryStream();
            imported.WriteToJson(written); // closes the stream
            string json = System.Text.Encoding.UTF8.GetString(written.ToArray());
            StringAssert.Contains(json, "LayerFromParent");

            Project project = Project.ReadFromJson(new MemoryStream(written.ToArray()));
            Layer rebars = project.LayerList.Find("rebars"), walls = project.LayerList.Find("walls");
            Block placed = project.GetActiveModel().AllObjects.OfType<Block>().Single();
            Line floating = LineAt(placed, LayerZeroY);

            Assert.AreSame(rebars, placed.Layer);
            Assert.IsTrue(floating.IsLayerFromParent);
            Assert.AreSame(rebars, floating.Layer);
            Assert.IsFalse(LineAt(placed, OwnLayerY).IsLayerFromParent);
            Assert.AreSame(project.LayerList.Find("green"), LineAt(placed, OwnLayerY).Layer);
            placed.Layer = walls;
            Assert.AreSame(walls, floating.Layer, "the child must follow the block's layer after reading");
            Assert.AreSame(walls, LineAt((Block)placed.Clone(), LayerZeroY).Layer);
        }

        /// <summary>
        /// A CADability that does not know "LayerFromParent" (2.0.x) ignores it and finds the object
        /// on the layer it was shown on, which is written with it: the file reads there as it did
        /// before layers could come from the parent.
        /// </summary>
        [TestMethod]
        public void JsonWritesTheResolvedLayerForReadersThatDoNotKnowTheLayerFromParent()
        {
            Project imported = ImportProject(SingleBlockDocument());
            MemoryStream written = new MemoryStream();
            imported.WriteToJson(written); // closes the stream
            string json = System.Text.Encoding.UTF8.GetString(written.ToArray());
            // what an older reader sees: the same file without the new property
            string older = System.Text.RegularExpressions.Regex.Replace(json, "\"LayerFromParent\"\\s*:\\s*true\\s*,?", "");
            Assert.AreNotEqual(json, older);

            Project project = Project.ReadFromJson(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(older)));
            Block placed = project.GetActiveModel().AllObjects.OfType<Block>().Single();
            Line line = LineAt(placed, LayerZeroY);
            Assert.IsFalse(line.IsLayerFromParent);
            Assert.AreSame(project.LayerList.Find("rebars"), line.Layer);
        }

        [TestMethod]
        public void ExplodingABlockGivesItsContentsFromParentTheLayerOfTheBlock()
        {
            Project project = ImportProject(SingleBlockDocument());
            Layer rebars = project.LayerList.Find("rebars"), walls = project.LayerList.Find("walls");
            Block placed = project.GetActiveModel().AllObjects.OfType<Block>().Single();

            // Block.Decompose is what the "explode" command of a block uses
            GeoObjectList parts = placed.Decompose();
            Line exploded = parts.OfType<Line>().Single(l => Math.Abs(l.StartPoint.y - LayerZeroY) < 1e-6);
            Assert.IsFalse(exploded.IsLayerFromParent, "outside the block there is no parent to follow");
            Assert.AreSame(rebars, exploded.Layer, "as in AutoCAD: exploded contents of layer 0 get the layer of the INSERT");
            Assert.AreEqual("green", parts.OfType<Line>().Single(l => Math.Abs(l.StartPoint.y - OwnLayerY) < 1e-6).Layer.Name);
            Assert.IsTrue(LineAt(placed, LayerZeroY).IsLayerFromParent, "the block itself is untouched");

            // the layer is fixed: it does not follow the block any more
            placed.Layer = walls;
            Assert.AreSame(rebars, exploded.Layer);

            // GeoObjectList.DecomposeBlocks lists the objects of the block themselves, which still belong to it
            // and are not changed; added to a model, they keep the layer of the block they are taken from
            Block copy = (Block)placed.Clone();
            GeoObjectList list = new GeoObjectList(copy);
            list.DecomposeBlocks(true);
            Assert.AreEqual(2, list.Count);
            Line decomposed = list.OfType<Line>().Single(l => Math.Abs(l.StartPoint.y - LayerZeroY) < 1e-6);
            Assert.AreSame(walls, decomposed.Layer);
            Model model = new Model();
            model.Add(list);
            Assert.AreSame(walls, decomposed.Layer);
            copy.Layer = rebars;
            Assert.AreSame(walls, decomposed.Layer, "in the model the line does not follow the block any more");
        }

        [TestMethod]
        public void ExplodingTheOuterBlockKeepsTheNestedContentsOnTheLayerOfTheNestedBlock()
        {
            Layer a = new Layer("A"), b = new Layer("B");
            Block inner = Block.Construct();
            Line line = MakeFromParentLine(LayerZeroY);
            inner.Add(line);
            inner.Layer = Layer.FromParent;
            Block outer = Block.Construct();
            outer.Add(inner);
            outer.Layer = a;
            Assert.AreSame(a, line.Layer);

            Block explodedInner = (Block)outer.Decompose().Single();
            Line explodedLine = (Line)explodedInner.Item(0);
            Assert.IsFalse(explodedInner.IsLayerFromParent, "the nested block takes the layer of the exploded block");
            Assert.AreSame(a, explodedInner.Layer);
            Assert.IsTrue(explodedLine.IsLayerFromParent, "its contents still follow the nested block");
            Assert.AreSame(a, explodedLine.Layer);
            explodedInner.Layer = b;
            Assert.AreSame(b, explodedLine.Layer);
        }

        [TestMethod]
        public void LayerFromParentIsTheLayerOfTheOwningBlock()
        {
            Layer a = new Layer("A"), b = new Layer("B");
            Line line = MakeFromParentLine(LayerZeroY);
            Assert.IsTrue(line.IsLayerFromParent);
            Assert.IsNull(line.Layer, "no parent, no layer; the placeholder itself is never returned");

            Block block = Block.Construct();
            block.Layer = a;
            block.Add(line);
            Assert.AreSame(a, line.Layer);
            block.Layer = b;
            Assert.AreSame(b, line.Layer);
            block.Layer = null;
            Assert.IsNull(line.Layer);
            block.Layer = a;

            // a copy stays "from parent"; outside a block it shows the layer of the original
            Line copy = (Line)line.Clone();
            Assert.IsTrue(copy.IsLayerFromParent);
            Assert.AreSame(a, copy.Layer);
            Block other = Block.Construct();
            other.Layer = b;
            other.Add(copy);
            Assert.AreSame(b, copy.Layer);
            Block clonedBlock = (Block)block.Clone();
            Assert.IsTrue(((Line)clonedBlock.Item(0)).IsLayerFromParent);
            clonedBlock.Layer = b;
            Assert.AreSame(b, clonedBlock.Item(0).Layer);
            Assert.AreSame(a, line.Layer);

            // a layer of its own ends it
            line.Layer = b;
            Assert.IsFalse(line.IsLayerFromParent);
            Assert.AreSame(b, line.Layer);
            block.Layer = a;
            Assert.AreSame(b, line.Layer);

            // set on an object that already is in a block
            line.Layer = Layer.FromParent;
            Assert.IsTrue(line.IsLayerFromParent);
            Assert.AreSame(a, line.Layer);
        }

        [TestMethod]
        public void ObjectTakenOutOfItsBlockShowsTheLayerItHadThere()
        {
            Layer a = new Layer("A"), b = new Layer("B");
            Line line = MakeFromParentLine(LayerZeroY);
            Block block = Block.Construct();
            block.Layer = a;
            block.Add(line);

            block.Remove(0);

            Assert.IsTrue(line.IsLayerFromParent, "still waiting for a parent");
            Assert.AreSame(a, line.Layer, "not without a layer all of a sudden");
            block.Layer = b;
            Assert.AreSame(a, line.Layer, "the block it left does not matter any more");
            Block other = Block.Construct();
            other.Layer = b;
            other.Add(line);
            Assert.AreSame(b, line.Layer);
        }

        [TestMethod]
        public void ContentsFromParentOfAReferencedBlockAreOnTheLayerOfTheBlockRef()
        {
            Layer a = new Layer("A"), b = new Layer("B");
            Block definition = Block.Construct();
            definition.Add(MakeFromParentLine(LayerZeroY));
            BlockRef first = BlockRef.Construct(definition), second = BlockRef.Construct(definition);
            first.Layer = a;
            second.Layer = b;

            Assert.AreSame(a, first.Flattened.Item(0).Layer);
            Assert.AreSame(b, second.Flattened.Item(0).Layer);
            CollectionAssert.Contains(DisplayListsByLayer(first).Keys, a);
            CollectionAssert.Contains(DisplayListsByLayer(second).Keys, b);
            Assert.AreSame(a, ((Block)first.Decompose().Single()).Item(0).Layer);
            Assert.IsTrue(((Line)definition.Item(0)).IsLayerFromParent, "the definition is shared and stays as it is");
        }

        [TestMethod]
        public void UndoRestoresTheLayerFromParent()
        {
            Project project = ImportProject(SingleBlockDocument());
            Layer rebars = project.LayerList.Find("rebars"), green = project.LayerList.Find("green");
            Block placed = project.GetActiveModel().AllObjects.OfType<Block>().Single();
            Line floating = LineAt(placed, LayerZeroY);

            floating.Layer = green;
            Assert.IsFalse(floating.IsLayerFromParent);
            Assert.IsTrue(project.Undo.UndoLastStep());
            Assert.IsTrue(floating.IsLayerFromParent, "undo must not fix the line to the layer it was shown on");
            Assert.AreSame(rebars, floating.Layer);

            // a path sets the layer of its segments as well, and reports the change itself
            Path path = Path.Construct();
            Line first = Line.Construct(), second = Line.Construct();
            first.SetTwoPoints(new GeoPoint(0, 50, 0), new GeoPoint(10, 50, 0));
            second.SetTwoPoints(new GeoPoint(10, 50, 0), new GeoPoint(10, 60, 0));
            path.Set(new ICurve[] { first, second });
            path.Layer = Layer.FromParent;
            placed.Add(path);
            path.Layer = green;
            Assert.AreSame(green, ((IGeoObject)path.Curves[0]).Layer);
            Assert.IsTrue(project.Undo.UndoLastStep());
            Assert.IsTrue(path.IsLayerFromParent);
            Assert.AreSame(rebars, path.Layer);
            Assert.AreSame(rebars, ((IGeoObject)path.Curves[0]).Layer);
        }

        [TestMethod]
        public void CompositeContentsFollowTheLayerFromParent()
        {
            Layer a = new Layer("A"), b = new Layer("B");
            Path path = Path.Construct();
            Line first = Line.Construct(), second = Line.Construct();
            first.SetTwoPoints(new GeoPoint(0, 0, 0), new GeoPoint(10, 0, 0));
            second.SetTwoPoints(new GeoPoint(10, 0, 0), new GeoPoint(10, 10, 0));
            path.Set(new ICurve[] { first, second });
            path.Layer = Layer.FromParent;
            Block block = Block.Construct();
            block.Layer = a;
            block.Add(path);

            Assert.AreSame(a, path.Layer);
            foreach (ICurve curve in path.Curves) Assert.AreSame(a, ((IGeoObject)curve).Layer, "the segments of a path follow the path");
            block.Layer = b;
            foreach (ICurve curve in path.Curves) Assert.AreSame(b, ((IGeoObject)curve).Layer);
            Dictionary<Layer, List<IGeoObject>> lists = DisplayListsByLayer(block);
            Assert.IsTrue(lists.ContainsKey(b));
            Assert.IsFalse(lists.ContainsKey(a));
        }

        [TestMethod]
        public void DxfHatchOnLayerZeroInABlockFollowsTheInsertWithItsContents()
        {
            CadDocument doc = new CadDocument();
            AcadLayer rebars = new AcadLayer("rebars") { Color = new AcadColor(1) };
            AcadLayer walls = new AcadLayer("walls") { Color = new AcadColor(4) };
            doc.Layers.Add(rebars);
            doc.Layers.Add(walls);
            BlockRecord block = new BlockRecord("filled");
            ACadSharp.Entities.Hatch solid = new ACadSharp.Entities.Hatch { IsSolid = true, Color = AcadColor.ByLayer, Layer = doc.Layers["0"] };
            solid.Paths.Add(new ACadSharp.Entities.Hatch.BoundaryPath(new ACadSharp.Entities.Hatch.BoundaryPath.Edge[]
            {
                new ACadSharp.Entities.Hatch.BoundaryPath.Polyline(new[] { new CSMath.XYZ(0, 0, 0), new CSMath.XYZ(10, 0, 0), new CSMath.XYZ(10, 10, 0), new CSMath.XYZ(0, 10, 0) }, true)
            }));
            block.Entities.Add(solid);
            doc.BlockRecords.Add(block);
            doc.Entities.Add(new AcadInsert(block) { Layer = rebars });

            Project project = ImportProject(doc);
            Layer rebarsLayer = project.LayerList.Find("rebars"), wallsLayer = project.LayerList.Find("walls");
            Block placed = project.GetActiveModel().AllObjects.OfType<Block>().Single();
            Hatch hatch = placed.Children.OfType<Hatch>().Single();

            Assert.IsTrue(hatch.IsLayerFromParent);
            Assert.AreSame(rebarsLayer, hatch.Layer);
            hatch.ConditionalRecalc();
            Assert.IsTrue(hatch.Count > 0);
            // the contents of a hatch are generated; they are sorted into the display lists with their own layer
            foreach (IGeoObject content in hatch.Children) Assert.AreSame(rebarsLayer, content.Layer);

            placed.Layer = wallsLayer;

            hatch.ConditionalRecalc();
            Assert.AreSame(wallsLayer, hatch.Layer);
            foreach (IGeoObject content in hatch.Children) Assert.AreSame(wallsLayer, content.Layer);
        }

        [TestMethod]
        public void PastingABlockKeepsItsContentsFromParent()
        {
            Project source = ImportProject(SingleBlockDocument());
            Block placed = source.GetActiveModel().AllObjects.OfType<Block>().Single();
            Project target = Project.CreateSimpleProject();
            Layer rebarsThere = new Layer("rebars");
            target.LayerList.Add(rebarsThere);

            // a block is pasted as a copy, with the layers of the project it is pasted into
            Block pasted = (Block)target.PrepareForPaste(placed.Clone());
            target.GetActiveModel().Add(pasted);
            Assert.AreSame(rebarsThere, pasted.Layer);
            Line floating = LineAt(pasted, LayerZeroY);
            Assert.IsTrue(floating.IsLayerFromParent);
            Assert.AreSame(rebarsThere, floating.Layer);
            Assert.AreSame(target.LayerList.Find("green"), LineAt(pasted, OwnLayerY).Layer);

            // a single object copied out of the block has no parent any more: it keeps the layer it showed
            Line single = (Line)target.PrepareForPaste(LineAt(placed, LayerZeroY).Clone());
            Assert.IsFalse(single.IsLayerFromParent);
            Assert.AreSame(rebarsThere, single.Layer);
        }

        private static AcadLine MakeLine(double y, AcadLayer layer)
        {
            return new AcadLine
            {
                StartPoint = new CSMath.XYZ(0, y, 0),
                EndPoint = new CSMath.XYZ(10, y, 0),
                Layer = layer,
                Color = AcadColor.ByLayer
            };
        }

        private static Line MakeFromParentLine(double y)
        {
            Line line = Line.Construct();
            line.SetTwoPoints(new GeoPoint(0, y, 0), new GeoPoint(10, y, 0));
            line.Layer = Layer.FromParent;
            return line;
        }

        private Project ImportProject(CadDocument doc, string suffix = "")
        {
            // the rows of a data driven test share the test name and may run at the same time
            string file = TestContext.TestName + suffix + ".dxf";
            DxfWriter.Write(file, doc);
            Project project = Project.ReadFromFile(file, "dxf");
            Assert.IsNotNull(project);
            return project;
        }

        private static Line LineAt(Block block, double y)
        {
            return AllLines(block).Single(l => Math.Abs(l.StartPoint.y - y) < 1e-6);
        }

        private static IEnumerable<Line> AllLines(Block block)
        {
            foreach (IGeoObject child in block.Children)
            {
                if (child is Line line) yield return line;
                else if (child is Block nested) foreach (Line l in AllLines(nested)) yield return l;
            }
        }

        private static GeoObjectList Pick(Model model, BoundingRect rect, params Layer[] visibleLayers)
        {
            return model.GetObjectsFromRect(rect, Projection.FromTop, new HashSet<Layer>(visibleLayers), PickMode.normal, null);
        }

        /// <summary>
        /// The objects of <paramref name="go"/> as a view sorts them into its display lists, which
        /// are kept per layer so that a layer can be shown and hidden as a whole.
        /// </summary>
        private static Dictionary<Layer, List<IGeoObject>> DisplayListsByLayer(IGeoObject go)
        {
            CategorizedDisplayLists lists = new CategorizedDisplayLists();
            go.PaintTo3DList(DispatchProxy.Create<IPaintTo3D, NoPaint>(), lists);
            return lists.layerCurveObjects;
        }

        /// <summary>An <see cref="IPaintTo3D"/> that paints nothing.</summary>
        public class NoPaint : DispatchProxy
        {
            protected override object Invoke(MethodInfo targetMethod, object[] args)
            {
                Type type = targetMethod.ReturnType;
                return type == typeof(void) || !type.IsValueType ? null : Activator.CreateInstance(type);
            }
        }
    }
}
