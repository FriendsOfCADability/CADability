using System.Reflection;
using CADability.GeoObject;
using CADability.UserInterface;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CADability.Tests
{
    /// <summary>
    /// The hotspots of a text sit on its frame, whatever its alignment. They were placed as if every text started at
    /// its location and stood above it: a text imported from DXF, attached at the top center, had them floating above
    /// it and reaching beyond its right end.
    /// </summary>
    [TestClass]
    public class TextHotspotTests
    {
        [TestMethod]
        public void hotspots_of_a_text_aligned_at_the_top_center_are_on_its_frame()
        {
            Text text = MakeText(Text.AlignMode.Top, Text.LineAlignMode.Center);
            var frameBox = text.GetBoundingCube(); // the frame of the text, which contains its location here
            Assert.AreEqual(text.Location.y, frameBox.Ymax, 1e-9, "test setup: the location is on the top edge");
            Assert.AreEqual(text.Location.x, (frameBox.Xmin + frameBox.Xmax) / 2.0, 1e-9, "test setup: the location is in the middle");

            ShowPropertyText entry = new ShowPropertyText(text, Frame());
            AssertAt(entry, "glyphDirHotspot", frameBox.Xmin, frameBox.Ymax, "glyph direction: top left corner");
            AssertAt(entry, "lineDirHotspot", frameBox.Xmax, frameBox.Ymin, "line direction: bottom right corner");
            AssertAt(entry, "sizeHotspot", text.Location.x, frameBox.Ymax, "size: middle of the top edge");
        }

        [TestMethod]
        public void hotspots_follow_a_change_of_the_alignment()
        {
            Text text = MakeText(Text.AlignMode.Bottom, Text.LineAlignMode.Left);
            ShowPropertyText entry = new ShowPropertyText(text, Frame());
            entry.Added(null);
            try
            {
                text.Alignment = Text.AlignMode.Top;
                text.LineAlignment = Text.LineAlignMode.Right;
                var frameBox = text.GetBoundingCube();
                AssertAt(entry, "glyphDirHotspot", frameBox.Xmin, frameBox.Ymax, "glyph direction after the change");
                AssertAt(entry, "lineDirHotspot", frameBox.Xmax, frameBox.Ymin, "line direction after the change");
            }
            finally
            {
                entry.Removed(null);
            }
        }

        private static Text MakeText(Text.AlignMode alignment, Text.LineAlignMode lineAlignment)
        {
            Text text = Text.Construct();
            text.Font = "Liberation Sans";
            text.TextString = "SCHNITT A-A";
            text.Location = new GeoPoint(100, 50, 0);
            text.LineDirection = GeoVector.XAxis;
            text.GlyphDirection = GeoVector.YAxis;
            text.TextSize = 5.0;
            text.Alignment = alignment;
            text.LineAlignment = lineAlignment;
            return text;
        }

        private static IFrame Frame()
        {
            IFrame frame = DispatchProxy.Create<IFrame, ModifyShellActionTests.FakeFrame>();
            ((ModifyShellActionTests.FakeFrame)(object)frame).Project = Project.CreateSimpleProject();
            return frame;
        }

        private static void AssertAt(ShowPropertyText entry, string field, double x, double y, string what)
        {
            IHotSpot hotspot = (IHotSpot)typeof(ShowPropertyText).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(entry);
            GeoPoint p = hotspot.GetHotspotPosition();
            Assert.AreEqual(x, p.x, 1e-9, what + ", x");
            Assert.AreEqual(y, p.y, 1e-9, what + ", y");
        }
    }
}
