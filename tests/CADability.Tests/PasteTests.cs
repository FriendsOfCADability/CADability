using CADability.Attribute;
using CADability.GeoObject;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Linq;

namespace CADability.Tests
{
    /// <summary>
    /// Tests for <see cref="Project.PrepareForPaste"/>: objects coming from the clipboard (JSON serialized, usually from
    /// another project) must be adapted to the project they are pasted into.
    /// </summary>
    [TestClass]
    public class PasteTests
    {
        // Serializes the objects like IUIService.SetClipboardData and reads them back like GetClipboardData.
        private static GeoObjectList ClipboardRoundTrip(GeoObjectList toCopy)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                new JsonSerialize().ToStream(ms, toCopy, closeStream: false);
                ms.Position = 0;
                return (GeoObjectList)new JsonSerialize().FromStream(ms);
            }
        }

        // A face of a box in a project of its own, the solid (and with it all its faces) on a layer with the given name.
        private static Face FaceOfBoxOnLayer(string layerName)
        {
            Project source = Project.CreateSimpleProject();
            Solid box = Make3D.MakeBox(GeoPoint.Origin, 10 * GeoVector.XAxis, 10 * GeoVector.YAxis, 10 * GeoVector.ZAxis);
            if (layerName != null) box.Layer = source.LayerList.CreateOrFind(layerName);
            source.GetActiveModel().Add(box);
            return box.Shells[0].Faces[0];
        }

        // A target project in which no style is the default for solids or curves.
        private static Project ProjectWithoutDefaultStyles()
        {
            Project target = Project.CreateSimpleProject();
            foreach (string name in target.StyleList.Names)
            {
                target.StyleList.Find(name).RemoveDefaultFor(Style.EDefaultFor.Solids | Style.EDefaultFor.Curves);
            }
            return target;
        }

        [TestMethod]
        public void PastedSingleFaceGetsEdgesOfItsOwn()
        {
            GeoObjectList pasted = ClipboardRoundTrip(new GeoObjectList(FaceOfBoxOnLayer("Parts")));
            Face fromClipboard = (Face)pasted[0];
            Assert.IsTrue(fromClipboard.AllEdges.Any(e => e.PrimaryFace != fromClipboard || e.SecondaryFace != null),
                "precondition: the face from the clipboard still shares its edges with the other faces of the box");

            Project target = ProjectWithoutDefaultStyles();
            Face face = (Face)target.PrepareForPaste(fromClipboard);

            Assert.AreNotSame(fromClipboard, face);
            Assert.AreEqual(4, face.AllEdges.Length);
            foreach (Edge edge in face.AllEdges)
            {
                Assert.AreSame(face, edge.PrimaryFace);
                Assert.IsNull(edge.SecondaryFace);
                Assert.AreSame(face, edge.Owner);
                Assert.AreSame(edge, (edge.Curve3D as IGeoObject).Owner);
            }
            foreach (Vertex vertex in face.Vertices)
            {
                Assert.AreEqual(2, vertex.Edges.Length, "a vertex of a single quadrilateral face has two edges");
            }

            // the snapping filter judges edge curves by the face owning the edge
            Filter filter = Filter.Construct();
            filter.Add(target.LayerList.Find("Parts"));
            foreach (Edge edge in face.AllEdges)
            {
                Assert.IsTrue(filter.Accept(edge.Curve3D as IGeoObject));
            }
        }

        [TestMethod]
        public void PastedLayerIsAddedWhenMissing()
        {
            GeoObjectList pasted = ClipboardRoundTrip(new GeoObjectList(FaceOfBoxOnLayer("Parts")));
            Project target = ProjectWithoutDefaultStyles();
            Assert.IsNull(target.LayerList.Find("Parts"));

            IGeoObject face = target.PrepareForPaste(pasted[0]);

            Layer added = target.LayerList.Find("Parts");
            Assert.IsNotNull(added);
            Assert.AreSame(added, face.Layer);
        }

        [TestMethod]
        public void PastedLayerIsReplacedBySameNamedLayer()
        {
            GeoObjectList pasted = ClipboardRoundTrip(new GeoObjectList(FaceOfBoxOnLayer("Parts")));
            Project target = ProjectWithoutDefaultStyles();
            Layer existing = target.LayerList.CreateOrFind("Parts");
            int layerCount = target.LayerList.Count;

            IGeoObject face = target.PrepareForPaste(pasted[0]);

            Assert.AreSame(existing, face.Layer);
            Assert.AreEqual(layerCount, target.LayerList.Count);
        }

        [TestMethod]
        public void ObjectsWithoutLayerGetTheLayerOfTheDefaultStyle()
        {
            Line line = Line.Construct();
            line.SetTwoPoints(GeoPoint.Origin, new GeoPoint(10, 0, 0));
            GeoObjectList pasted = ClipboardRoundTrip(new GeoObjectList(FaceOfBoxOnLayer(null), line));
            Assert.IsNull(pasted[0].Layer);
            Assert.IsNull(pasted[1].Layer);

            Project target = ProjectWithoutDefaultStyles();
            Style solidStyle = new Style("SolidStyle") { Layer = target.LayerList.CreateOrFind("SolidLayer") };
            solidStyle.SetDefaultFor(Style.EDefaultFor.Solids);
            target.StyleList.Add(solidStyle);
            Style curveStyle = new Style("CurveStyle") { Layer = target.LayerList.CreateOrFind("CurveLayer") };
            curveStyle.SetDefaultFor(Style.EDefaultFor.Curves);
            target.StyleList.Add(curveStyle);

            Assert.AreSame(solidStyle.Layer, target.PrepareForPaste(pasted[0]).Layer);
            Assert.AreSame(curveStyle.Layer, target.PrepareForPaste(pasted[1]).Layer);
        }

        [TestMethod]
        public void ObjectsWithoutLayerKeepNullWithoutDefaultStyle()
        {
            Line line = Line.Construct();
            line.SetTwoPoints(GeoPoint.Origin, new GeoPoint(10, 0, 0));
            GeoObjectList pasted = ClipboardRoundTrip(new GeoObjectList(FaceOfBoxOnLayer(null), line));

            Project target = ProjectWithoutDefaultStyles();

            Assert.IsNull(target.PrepareForPaste(pasted[0]).Layer);
            Assert.IsNull(target.PrepareForPaste(pasted[1]).Layer);
        }
    }
}
